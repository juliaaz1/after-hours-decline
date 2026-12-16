using AfterHoursDecline.Deciding;
using AfterHoursDecline.Graph;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class DeclineRunnerTests : IDisposable
{
    private const string Message = "Outside my working hours.";
    private const string Account = "uid1.utid";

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
        PartlyOutsidePolicy partlyOutside = PartlyOutsidePolicy.Ignore,
        int horizonDays = 60) =>
        new(horizonDays, 5, action, partlyOutside, message, handleExistingInvites, maxResponsesPerRun, new AllowList([], [], []));

    private DeclineRunner Runner(DeclineSettings? settings = null, Instant? now = null, FakeMailbox? mailbox = null)
    {
        var s = settings ?? Settings();
        return new DeclineRunner(
            mailbox ?? _mailbox, new InviteDecider(s), s, new FirstRunMarker(_dataDir), new FakeClock(now ?? Now), _stdout, _logger);
    }

    private static RunResult Counts(RunResult result) => result with { Problem = null, SignIn = null, Hours = null };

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
        File.WriteAllText(MarkerPath, $"{at} {Account}");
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

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 2, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 0, 0, true), Counts(result));
        Assert.Empty(_mailbox.Responses);
        Assert.Contains(nameof(HttpRequestException), _logger.AllText());
        Assert.DoesNotContain("Quarterly", _logger.AllText());
    }

    [Fact]
    public async Task RunOnce_Result_CarriesTheWorkingHoursItRead()
    {
        WriteMarker(MarkerTime);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Same(MondayToFriday, result.Hours);
        Assert.Null(result.Problem);
        Assert.Null(result.SignIn);
    }

    [Fact]
    public async Task RunOnce_WorkingHoursReadFails_ProblemIsTheErrorTextAndHoursAreNull()
    {
        _mailbox.HoursError = new HttpRequestException("Quarterly budget review pat@example.com");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(nameof(HttpRequestException), result.Problem);
        Assert.Null(result.Hours);
        Assert.Null(result.SignIn);
    }

    [Fact]
    public async Task RunOnce_SavedSignInExpired_ResultHasSignIn()
    {
        _mailbox.HoursError = new DeclineConfigurationException(Constants.SignInExpiredMessage, SignInFailure.Expired);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(Constants.SignInExpiredMessage, result.Problem);
        Assert.Equal(SignInFailure.Expired, result.SignIn);
    }

    [Fact]
    public async Task RunOnce_InviteReadFails_ProblemIsTheErrorTextAndHoursAreKept()
    {
        WriteMarker(MarkerTime);
        _mailbox.InvitesError = new HttpRequestException("Quarterly budget review");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(nameof(HttpRequestException), result.Problem);
        Assert.Same(MondayToFriday, result.Hours);
    }

    [Fact]
    public async Task RunOnce_MoreResponsesThanCap_ProblemIsTheCapSentence()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal("This run would send 2 answers, more than maxResponsesPerRun (1), so it sent none.", result.Problem);
        Assert.Same(MondayToFriday, result.Hours);
        AssertNoPrivateText(result.Problem!);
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

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(1, 0, 1, false), Counts(result));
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

        Assert.Equal(new RunResult(1, 0, 0, false, 1), Counts(result));
        Assert.Equal(Constants.ExitOk, result.ExitCode);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("gone"));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Contains(_logger.Entries, e => e.Message == "Run finished: 1 declined, 0 tentative, 1 left alone, dry run False");
        AssertNoPrivateText(_logger.AllText());
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(-6, false)]
    [InlineData(-90, true)]
    public async Task RunOnce_ComputerClockOffByMoreThanFiveMinutes_SkipsWithAWarning(int serverMinutesAhead, bool dryRun)
    {
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.ServerTime = Now + Duration.FromMinutes(serverMinutesAhead);

        var result = await Runner().RunOnceAsync(dryRun, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, true), Counts(result));
        Assert.Empty(_mailbox.Responses);
        Assert.Empty(_mailbox.Reads);
        Assert.False(File.Exists(MarkerPath));
        var warning = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains($"clock is off by {Math.Abs(serverMinutesAhead)} minutes", warning.Message);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-5)]
    public async Task RunOnce_ComputerClockWithinFiveMinutes_Answers(int serverMinutesAhead)
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.ServerTime = Now + Duration.FromMinutes(serverMinutesAhead);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(result));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    private const string ExchangeAddress ="/O=EXCHANGELABS/OU=EXCHANGE ADMINISTRATIVE GROUP/CN=RECIPIENTS/CN=PAT";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunOnce_OrganizersWithoutAt_LogsOneWarningWithTheCountWhenAllowListsAreSet(bool dryRun)
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(
        [
            Weekend() with { OrganizerAddress = ExchangeAddress },
            Evening() with { OrganizerAddress = ExchangeAddress + "2" },
            WeekendAllDay(),
            Weekend(CreatedBeforeMarker) with { EventId = "evt-held-1", OrganizerAddress = ExchangeAddress + "3" }
        ]);
        var settings = Settings() with { Allow = new AllowList(["lee@partner.test"], ["partner.test"], []) };

        var result = await Runner(settings).RunOnceAsync(dryRun, CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false), Counts(result));
        var warning = Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains("2 invites", warning.Message);
        Assert.Contains("allow.domains", warning.Message);
        Assert.DoesNotContain("EXCHANGE", _logger.AllText());
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RunOnce_OrganizersWithoutAt_NoAllowLists_LogsNoWarning()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Weekend() with { OrganizerAddress = ExchangeAddress });

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task RunOnce_InviteChangedBeforeAnswering_IsLeftAlone()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening()]);
        _mailbox.RespondOutcome = id => id == "evt-evening-91bc" ? ResponseOutcome.Changed : ResponseOutcome.Sent;

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false, 1), Counts(result));
        Assert.Equal("evt-weekend-7f3a", Assert.Single(_mailbox.Responses).EventId);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("changed since"));
        Assert.DoesNotContain(_logger.Entries, e => e.Level >= LogLevel.Warning);
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RunOnce_SeriesChangedBeforeAnswering_IsLeftAlone()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());
        _mailbox.RespondOutcome = _ => ResponseOutcome.Changed;

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false, 1), Counts(result));
        Assert.Equal(["evt-sync-master"], _mailbox.SeriesAnswered);
        Assert.Empty(_mailbox.Responses);
    }

    [Fact]
    public async Task DryRun_PrintsLocalTimesAndSendsNothing()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening(), WeekendAllDay()]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Empty(_mailbox.Responses);
        Assert.Equal(new RunResult(3, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 1, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(0, 0, 0, false), Counts(result));
        Assert.Empty(_mailbox.Responses);
        Assert.Equal(new FirstRun(Now, Account), new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public async Task FirstRealRun_WithServerTime_CreatesMarkerAtServerTime()
    {
        _mailbox.ServerTime = Now + Duration.FromMinutes(3);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new FirstRun(Now + Duration.FromMinutes(3), Account), new FirstRunMarker(_dataDir).Read());
    }

    [Fact]
    public async Task DryRun_NoMarker_WithServerTime_HoldsInvitesCreatedBeforeServerTime()
    {
        _mailbox.ServerTime = Now + Duration.FromMinutes(2);
        _mailbox.Invites.AddRange([Weekend(Now + Duration.FromMinutes(1)), Evening(Now + Duration.FromMinutes(3))]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["decline 2026-12-09 18:00", "held decline 2026-12-12 07:30"], AnswerLines());
    }

    [Fact]
    public async Task RunOnce_NoServerTime_LogsOnceThatTheClockCheckWasSkipped()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Weekend());

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        var skipped = Assert.Single(_logger.Entries, e => e.Message.Contains("clock check"));
        Assert.Equal(LogLevel.Information, skipped.Level);
        Assert.Equal("Microsoft's reply had no Date header, so the clock check was skipped", skipped.Message);
    }

    [Fact]
    public async Task RunOnce_ServerTime_DoesNotLogThatTheClockCheckWasSkipped()
    {
        WriteMarker(MarkerTime);
        _mailbox.ServerTime = Now;

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("clock check"));
    }

    [Fact]
    public async Task RunOnce_CutoffComesFromMarker()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Evening(CreatedAfterMarker)]);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal("evt-evening-91bc", Assert.Single(_mailbox.Responses).EventId);
        Assert.Equal(new FirstRun(MarkerTime, Account), new FirstRunMarker(_dataDir).Read());
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("first-run time"));
    }

    [Theory]
    [InlineData("2026-12-01T00:00:00Z uid2.utid")]
    [InlineData("2026-12-01T00:00:00Z")]
    public async Task RealRun_MarkerForAnotherAccountOrWithoutAnAccount_RecordsANewFirstRunTime(string saved)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, saved);
        _mailbox.Invites.AddRange([Weekend(CreatedAfterMarker), Evening(Now + Duration.FromMinutes(1))]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal("evt-evening-91bc", Assert.Single(_mailbox.Responses).EventId);
        Assert.Equal(new FirstRun(Now, Account), new FirstRunMarker(_dataDir).Read());
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("first-run time was reset"));
    }

    [Theory]
    [InlineData("2026-12-01T00:00:00Z uid2.utid")]
    [InlineData("2026-12-01T00:00:00Z")]
    public async Task DryRun_MarkerForAnotherAccountOrWithoutAnAccount_HoldsOlderInvitesAndKeepsTheFile(string saved)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, saved);
        _mailbox.Invites.AddRange([Weekend(CreatedAfterMarker), Evening(Now + Duration.FromMinutes(1))]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["decline 2026-12-09 18:00", "held decline 2026-12-12 07:30"], AnswerLines());
        Assert.Equal(saved, File.ReadAllText(MarkerPath));
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("first-run time is reset"));
    }

    [Fact]
    public async Task DryRun_MarkerForTheSameAccount_UsesItAndSaysNothingAboutAReset()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Evening(CreatedAfterMarker)]);

        await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(["decline 2026-12-09 18:00", "held decline 2026-12-12 07:30"], AnswerLines());
        Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains("first-run time"));
    }

    [Fact]
    public async Task RunOnce_HandleExistingInvites_UsesNoCutoff()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(CreatedBeforeMarker), Evening(Instant.FromUtc(2020, 1, 1, 0, 0))]);

        var result = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(result));
    }

    [Fact]
    public async Task FirstRealRun_HandleExistingInvites_AnswersOlderInvitesAndCreatesNoMarker()
    {
        _mailbox.Invites.AddRange([Weekend(), Evening()]);

        var result = await Runner(Settings(handleExistingInvites: true)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(2, 0, 0, false), Counts(real));
        Assert.Equal(new RunResult(2, 0, 0, false), Counts(dry));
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

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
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

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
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

    private static readonly LocalDate FirstDay = new(2026, 12, 8);
    private static readonly LocalDate HorizonEnd = new(2027, 2, 5);

    private static Invite Occurrence(
        string seriesMasterId, LocalDate day, int hour, int minutes = 30, Instant? created = null, int minute = 0) =>
        Timed(
            $"{seriesMasterId}-{day:yyyyMMdd}",
            (day + new LocalTime(hour, minute)).InZoneStrictly(Pacific).ToInstant(),
            (day + new LocalTime(hour, minute)).InZoneStrictly(Pacific).ToInstant() + Duration.FromMinutes(minutes),
            "Morning standup",
            "lead@example.com",
            created) with
        {
            SeriesMasterId = seriesMasterId,
            Type = InviteType.Occurrence
        };

    private static List<Invite> Series(
        string seriesMasterId, int hour, Period step, Func<LocalDate, bool>? onDay = null, Instant? created = null)
    {
        var occurrences = new List<Invite>();
        for (var day = FirstDay; day < HorizonEnd; day += step)
        {
            if (onDay?.Invoke(day) ?? true)
            {
                occurrences.Add(Occurrence(seriesMasterId, day, hour, created: created));
            }
        }
        return occurrences;
    }

    private static List<Invite> WeekdayStandup(Instant? created = null) =>
        Series("evt-standup-master", 7, Period.FromDays(1), MondayToFriday.IsWorkingDay, created);

    private static List<Invite> WeeklyEveningSync(Instant? created = null) =>
        Series("evt-sync-master", 18, Period.FromWeeks(1), created: created);

    [Fact]
    public async Task RunOnce_DailySeriesBeforeHours_AnswersTheSeriesOnceAndStillAnswersOtherInvites()
    {
        WriteMarker(MarkerTime);
        var standup = WeekdayStandup();
        _mailbox.Invites.AddRange([.. standup, Weekend(), Evening()]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.True(standup.Count > 20);
        Assert.Equal(new RunResult(3, 0, 0, false), Counts(result));
        Assert.Equal(["evt-standup-master"], _mailbox.SeriesAnswered);
        Assert.Equal(
            [
                new SentResponse("evt-weekend-7f3a", Decision.Decline, Message),
                new SentResponse("evt-standup-master", Decision.Decline, Message),
                new SentResponse("evt-evening-91bc", Decision.Decline, Message)
            ],
            _mailbox.Responses.OrderByDescending(r => r.EventId));
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RunOnce_SeriesInsideAnUnavailableBlock_AnswersTheSeriesOnce()
    {
        WriteMarker(MarkerTime);
        var lunch = new UnavailableBlock(
            new HashSet<IsoDayOfWeek>(MondayToFriday.Days), new LocalTime(12, 0), new LocalTime(13, 0));
        var settings = Settings() with { Unavailable = [lunch] };
        var mondays = Series("evt-lunch-master", 12, Period.FromDays(1), day => day.DayOfWeek == IsoDayOfWeek.Monday);
        _mailbox.Invites.AddRange(mondays);

        var result = await Runner(settings).RunOnceAsync(false, CancellationToken.None);

        Assert.True(mondays.Count > 4);
        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["evt-lunch-master"], _mailbox.SeriesAnswered);
    }

    [Fact]
    public async Task RunOnce_WeeklySeries_SendsOneAnswerForTheSeries()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());

        var result = await Runner(Settings(ResponseAction.Tentative)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 1, 0, false), Counts(result));
        Assert.Equal(
            new SentResponse("evt-sync-master", Decision.Tentative, Message),
            Assert.Single(_mailbox.Responses));
    }

    private static List<Invite> MixedSeries() =>
    [
        Occurrence("evt-mixed-master", FirstDay, 18),
        Occurrence("evt-mixed-master", FirstDay.PlusDays(1), 18),
        Occurrence("evt-mixed-master", FirstDay.PlusDays(2), 18),
        Occurrence("evt-mixed-master", FirstDay.PlusDays(3), 10) with { Type = InviteType.Exception },
        Weekend()
    ];

    [Fact]
    public async Task RunOnce_SeriesWithAnOccurrenceInsideHours_AnswersEachOccurrenceAndCountsEachAnswerForTheCap()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(MixedSeries());

        var result = await Runner(Settings(maxResponsesPerRun: 4)).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(4, 0, 0, false), Counts(result));
        Assert.Equal(
            ["evt-mixed-master-20261208", "evt-mixed-master-20261209", "evt-mixed-master-20261210", "evt-weekend-7f3a"],
            _mailbox.Responses.Select(r => r.EventId).Order());
    }

    [Fact]
    public async Task RunOnce_SeriesAnsweredOneByOneOverTheCap_AnswersNone()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(MixedSeries());

        var result = await Runner(Settings(maxResponsesPerRun: 3)).RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Contains("would send 4 answers", Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error).Message);
    }

    [Fact]
    public async Task RunOnce_DailySeriesAnsweredOneByOne_AnswersOnlyTheNextSevenDays()
    {
        WriteMarker(MarkerTime);
        var daily = Series("evt-daily-master", 7, Period.FromDays(1));
        _mailbox.Invites.AddRange(
        [
            .. daily,
            Occurrence("evt-daily-master", FirstDay, 10) with { EventId = "evt-daily-moved", Type = InviteType.Exception }
        ]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.True(daily.Count > 50);
        Assert.Equal(new RunResult(7, 0, 0, false), Counts(result));
        Assert.Equal(
            Enumerable.Range(8, 7).Select(day => $"evt-daily-master-202612{day:00}"),
            _mailbox.Responses.Select(r => r.EventId).Order());
    }

    [Fact]
    public async Task RunOnce_DailySeriesAnsweredOneByOneOverACapOfOne_AnswersNoneAndSaysHowMany()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(
        [
            .. Series("evt-daily-master", 7, Period.FromDays(1)),
            Occurrence("evt-daily-master", FirstDay, 10) with { EventId = "evt-daily-moved", Type = InviteType.Exception }
        ]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Contains("would send 7 answers", Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error).Message);
    }

    [Fact]
    public async Task RunOnce_SeriesWithMixedAnswers_AnswersEachOccurrence()
    {
        WriteMarker(MarkerTime);
        var master = "evt-mixed-master";
        _mailbox.Invites.AddRange([Occurrence(master, FirstDay, 18), Occurrence(master, FirstDay.PlusDays(1), 16, 60, minute: 30)]);

        var result = await Runner(Settings(partlyOutside: PartlyOutsidePolicy.Tentative))
            .RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 1, 0, false), Counts(result));
        Assert.DoesNotContain(_mailbox.Responses, r => r.EventId == master);
    }

    [Fact]
    public async Task RunOnce_SeriesWithAnOccurrenceTheOwnerAnswered_AnswersOccurrencesInTheNextSevenDaysNotTheSeries()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        _mailbox.SeriesNotAllPending.Add("evt-sync-master");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.True(sync.Count > 1);
        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal("evt-sync-master-20261208", Assert.Single(_mailbox.Responses).EventId);
    }

    [Fact]
    public async Task RunOnce_SeriesWithAnOccurrenceInProgress_WaitsUntilItEnds()
    {
        WriteMarker(MarkerTime);
        var master = "evt-running-master";
        _mailbox.Invites.AddRange(
        [
            Occurrence(master, new LocalDate(2026, 12, 7), 8, 60, minute: 30),
            Occurrence(master, new LocalDate(2026, 12, 12), 8, 60, minute: 30),
            Occurrence(master, new LocalDate(2026, 12, 19), 8, 60, minute: 30),
            Evening()
        ]);

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal("evt-evening-91bc", Assert.Single(_mailbox.Responses).EventId);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("in progress"));
    }

    [Fact]
    public async Task RunOnce_TwoSeriesOverACapOfOne_AnswersNone()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([.. WeekdayStandup(), .. WeeklyEveningSync()]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(false, CancellationToken.None);

        Assert.True(result.Skipped);
        Assert.Empty(_mailbox.Responses);
        Assert.Equal(
            "This run would send 2 answers, more than maxResponsesPerRun (1), so it sent none. "
            + "Check your Outlook working hours and settings, or raise maxResponsesPerRun if that many is expected.",
            Assert.Single(_logger.Entries, e => e.Level == LogLevel.Error).Message);
    }

    [Fact]
    public async Task DryRun_Series_PrintsOneLineForTheSeries()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([.. WeeklyEveningSync(), .. WeekdayStandup(), Evening()]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(3, 0, 0, false), Counts(result));
        Assert.Equal(
            ["decline series 2026-12-08 07:00", "decline series 2026-12-08 18:00", "decline 2026-12-09 18:00"],
            AnswerLines());
        Assert.Empty(_mailbox.Responses);
        AssertNoPrivateText(_stdout.ToString());
    }

    [Fact]
    public async Task DryRun_SeriesCreatedBeforeFirstRun_PrintsOneHeldLine()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([.. WeeklyEveningSync(CreatedBeforeMarker), .. WeekdayStandup()]);

        var result = await Runner(Settings(maxResponsesPerRun: 1)).RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["decline series 2026-12-08 07:00", "held decline series 2026-12-08 18:00"], AnswerLines());
    }

    [Fact]
    public async Task RealRun_SeriesCreatedBeforeFirstRun_SendsNothing()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync(CreatedBeforeMarker));

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(0, 0, 0, false), Counts(result));
        Assert.Empty(_mailbox.Responses);
        Assert.Empty(_mailbox.SeriesReads);
    }

    [Fact]
    public async Task DryRun_SeriesPartlyCreatedBeforeFirstRun_ListsEachOccurrence()
    {
        WriteMarker(MarkerTime);
        var master = "evt-sync-master";
        _mailbox.Invites.AddRange(
        [
            Occurrence(master, FirstDay, 18, created: CreatedBeforeMarker),
            Occurrence(master, FirstDay.PlusDays(1), 18)
        ]);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["held decline 2026-12-08 18:00", "decline 2026-12-09 18:00"], AnswerLines());
    }

    [Fact]
    public async Task DryRun_SeriesAnsweredOneByOne_ListsOnlyTheNextSevenDays()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        _mailbox.SeriesNotAllPending.Add(SyncMaster);

        var result = await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Equal(["decline 2026-12-08 18:00"], AnswerLines());
    }

    private const string SyncMaster = "evt-sync-master";

    private static List<Invite> Instances(
        string seriesMasterId,
        LocalDate first,
        LocalTime time,
        Period step,
        Instant to,
        DateTimeZone zone,
        Func<LocalDate, bool>? onDay = null)
    {
        var instances = new List<Invite>();
        for (var day = first; (day + time).InZoneLeniently(zone).ToInstant() < to; day += step)
        {
            if (onDay?.Invoke(day) ?? true)
            {
                var start = (day + time).InZoneLeniently(zone).ToInstant();
                instances.Add(Timed(
                    $"{seriesMasterId}-{day:yyyyMMdd}",
                    start,
                    start + Duration.FromMinutes(30),
                    "Morning standup",
                    "lead@example.com") with
                {
                    SeriesMasterId = seriesMasterId,
                    Type = InviteType.Occurrence
                });
            }
        }
        return instances;
    }

    private static void AssertAnsweredOneByOne(FakeMailbox mailbox, params string[] eventIds)
    {
        Assert.Empty(mailbox.SeriesAnswered);
        Assert.Equal(eventIds, mailbox.Responses.Select(r => r.EventId).Order());
    }

    [Fact]
    public async Task RunOnce_WeeklySeries_ReadsTheSeriesForTheNextYear()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new SeriesReadCall(SyncMaster, Now, Now + Duration.FromDays(366)), Assert.Single(_mailbox.SeriesReads));
        Assert.Equal([SyncMaster], _mailbox.SeriesAnswered);
    }

    [Fact]
    public async Task RunOnce_SeriesWithMeetingsInsideHoursAfterAOneDayHorizon_AnswersOnlyTheMeetingOutsideHours()
    {
        WriteMarker(MarkerTime);
        const string master = "evt-split-master";
        var fridayEvening = Local(12, 11, 18);
        var saturday = Occurrence(master, new LocalDate(2026, 12, 12), 7);
        _mailbox.Invites.Add(saturday);
        _mailbox.Series[master] = (_, to) => new SeriesRead(
            "ck-1",
            true,
            [
                .. Instances(master, new LocalDate(2026, 12, 12), new LocalTime(7, 0), Period.FromWeeks(1), to, Pacific),
                .. Instances(master, new LocalDate(2026, 12, 14), new LocalTime(10, 0), Period.FromWeeks(1), to, Pacific)
            ],
            true);

        var result = await Runner(Settings(horizonDays: 1), fridayEvening).RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), Counts(result));
        Assert.Empty(_mailbox.SeriesAnswered);
        Assert.Equal(saturday.EventId, Assert.Single(_mailbox.Responses).EventId);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("one by one"));
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task RunOnce_SeriesThatMovesIntoHoursWhenDaylightSavingStartsInTheOrganizersZone_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var london = DateTimeZoneProviders.Tzdb["Europe/London"];
        var newYork = DateTimeZoneProviders.Tzdb["America/New_York"];
        var londonHours = MondayToFriday with { Start = new LocalTime(9, 0), Zone = london };
        var mailbox = new FakeMailbox(londonHours);
        var now = new LocalDateTime(2026, 12, 7, 9, 0).InZoneStrictly(london).ToInstant();
        const string master = "evt-newyork-master";
        List<Invite> Noon(Instant to) =>
            Instances(master, new LocalDate(2026, 12, 7), new LocalTime(12, 0), Period.FromDays(1), to, newYork, MondayToFriday.IsWorkingDay);
        mailbox.Invites.AddRange(Noon(now + Duration.FromDays(60)));
        mailbox.Series[master] = (_, to) => new SeriesRead("ck-1", true, Noon(to), true);
        var settings = Settings();

        await Runner(settings, now, mailbox).RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(mailbox, [.. Enumerable.Range(7, 5).Select(day => $"{master}-202612{day:00}")]);
        var decider = new InviteDecider(settings);
        var all = Noon(now + Duration.FromDays(366));
        Assert.Equal(Decision.Decline, decider.Decide(all.Single(i => i.EventId == master + "-20261208"), londonHours));
        Assert.Equal(Decision.None, decider.Decide(all.Single(i => i.EventId == master + "-20270315"), londonHours));
        Assert.Equal(Decision.Decline, decider.Decide(all.Single(i => i.EventId == master + "-20270329"), londonHours));
    }

    [Fact]
    public async Task RunOnce_SeriesWithAMeetingMovedIntoHoursAfterTheHorizon_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        var moved = Occurrence(SyncMaster, new LocalDate(2027, 3, 2), 10) with { Type = InviteType.Exception };
        _mailbox.Series[SyncMaster] = (_, to) => new SeriesRead("ck-1", true, [.. sync, moved], true);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }

    [Fact]
    public async Task RunOnce_SeriesWithAMeetingNotPendingAfterTheHorizon_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        _mailbox.Series[SyncMaster] = (_, to) => new SeriesRead("ck-1", true, sync, false);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }

    [Fact]
    public async Task RunOnce_SeriesWhoseMasterIsNotPending_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        _mailbox.Series[SyncMaster] = (_, to) => new SeriesRead("ck-1", false, sync, true);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }

    [Fact]
    public async Task RunOnce_SeriesThatEndsWithinAYear_IsAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        _mailbox.Series[SyncMaster] = (_, _) => new SeriesRead("ck-1", true, sync, true);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal([SyncMaster], _mailbox.SeriesAnswered);
    }

    [Fact]
    public async Task RunOnce_SeriesWithNoInstancesRead_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());
        _mailbox.Series[SyncMaster] = (_, to) => new SeriesRead("ck-1", true, [], true);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }

    [Fact]
    public async Task RunOnce_SeriesWithALaterMeetingCreatedBeforeTheFirstRun_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        var sync = WeeklyEveningSync();
        _mailbox.Invites.AddRange(sync);
        var older = Occurrence(SyncMaster, new LocalDate(2027, 3, 2), 18, created: CreatedBeforeMarker);
        _mailbox.Series[SyncMaster] = (_, to) => new SeriesRead("ck-1", true, [.. sync, older], true);

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }

    [Fact]
    public async Task RunOnce_SeriesWithAnInstanceInProgress_IsNotAnsweredAsAWhole()
    {
        WriteMarker(MarkerTime);
        const string master = "evt-saturday-master";
        var saturdayMorning = Local(12, 12, 7, 15);
        List<Invite> Saturdays(Instant to) =>
            Instances(master, new LocalDate(2026, 12, 12), new LocalTime(7, 0), Period.FromWeeks(1), to, Pacific);
        _mailbox.Invites.AddRange(Saturdays(saturdayMorning + Duration.FromDays(60)).Skip(1));
        _mailbox.Series[master] = (_, to) => new SeriesRead("ck-1", true, Saturdays(to), true);

        await Runner(now: saturdayMorning).RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, master + "-20261219");
        Assert.DoesNotContain(_mailbox.Responses, r => r.EventId == master + "-20261212");
    }

    [Fact]
    public async Task RunOnce_SeriesReadFails_AnswersItsMeetingsOneByOneAndLogsAWarning()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());
        _mailbox.SeriesError = new HttpRequestException("Morning standup lead@example.com");

        var result = await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(0, result.Failed);
        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
        Assert.Single(_logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Contains(nameof(HttpRequestException), _logger.AllText());
        Assert.DoesNotContain("Morning standup", _logger.AllText());
        AssertNoPrivateText(_logger.AllText());
    }

    [Fact]
    public async Task DryRun_SeriesCreatedBeforeFirstRun_ReadsTheSeries()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync(CreatedBeforeMarker));

        await Runner().RunOnceAsync(true, CancellationToken.None);

        Assert.Single(_mailbox.SeriesReads);
    }

    [Fact]
    public async Task RunOnce_Series_AnswersWithTheChangeKeyItRead()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());
        _mailbox.ChangeKey = "ck-7";

        await Runner().RunOnceAsync(false, CancellationToken.None);

        Assert.Equal([SyncMaster], _mailbox.SeriesAnswered);
        Assert.Equal(["ck-7"], _mailbox.SeriesChangeKeys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task RunOnce_SeriesReadWithoutAChangeKey_IsNotAnsweredAsAWhole(string? changeKey)
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange(WeeklyEveningSync());
        _mailbox.ChangeKey = changeKey;

        await Runner().RunOnceAsync(false, CancellationToken.None);

        AssertAnsweredOneByOne(_mailbox, SyncMaster + "-20261208");
    }
}
