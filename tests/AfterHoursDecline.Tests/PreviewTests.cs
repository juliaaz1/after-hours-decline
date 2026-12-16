using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class PreviewTests : IDisposable
{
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

    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-preview-tests", Guid.NewGuid().ToString("N"));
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

    private static Invite Timed(string id, Instant start, Instant end, string subject, string organizer, Instant? created = null) =>
        new(id, start, end, false, null, null, subject, organizer, created ?? CreatedAfterMarker);

    private static Invite Weekend(Instant? created = null) =>
        Timed("evt-weekend-7f3a", Local(12, 12, 7, 30), Local(12, 12, 8, 0), "Quarterly budget review", "pat@example.com", created);

    private static Invite Evening(Instant? created = null) =>
        Timed("evt-evening-91bc", Local(12, 9, 18, 0), Local(12, 9, 18, 30), "Late vendor call", "lee@example.com", created);

    private static Invite Inside() =>
        Timed("evt-inside-55d0", Local(12, 8, 10, 0), Local(12, 8, 10, 30), "Design review", "sam@example.com");

    private static Invite HalfInside() =>
        Timed("evt-half-2b6e", Local(12, 8, 16, 30), Local(12, 8, 17, 30), "Wrap up sync", "jo@example.com");

    private static Invite WeekendAllDay() =>
        new(
            "evt-allday-c2e8",
            Instant.FromUtc(2026, 12, 12, 0, 0),
            Instant.FromUtc(2026, 12, 14, 0, 0),
            true,
            new LocalDate(2026, 12, 12),
            new LocalDate(2026, 12, 14),
            "Weekend retreat",
            "kim@example.com",
            CreatedAfterMarker);

    private static Invite EveningOccurrence(LocalDate day) =>
        Timed(
            $"evt-series-{day:yyyyMMdd}",
            (day + new LocalTime(18, 0)).InZoneStrictly(Pacific).ToInstant(),
            (day + new LocalTime(18, 30)).InZoneStrictly(Pacific).ToInstant(),
            "Evening standup",
            "lead@example.com") with
        {
            SeriesMasterId = "evt-series-master",
            Type = InviteType.Occurrence
        };

    private static DeclineSettings Settings(
        ResponseAction action = ResponseAction.Decline,
        int maxResponsesPerRun = 20,
        PartlyOutsidePolicy partlyOutside = PartlyOutsidePolicy.Ignore) =>
        new(60, 5, action, partlyOutside, "Outside my working hours.", false, maxResponsesPerRun, new AllowList([], [], []));

    private DeclineRunner Runner(DeclineSettings? settings = null)
    {
        var s = settings ?? Settings();
        return new DeclineRunner(
            _mailbox, new InviteDecider(s), s, new FirstRunMarker(_dataDir), new FakeClock(Now), _stdout, _logger);
    }

    private void WriteMarker(Instant at)
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(MarkerPath, $"{at} {Account}");
    }

    [Fact]
    public async Task Preview_SendsNothing()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening(), WeekendAllDay()]);

        var result = await Runner().PreviewAsync(CancellationToken.None);

        Assert.Empty(_mailbox.Responses);
        Assert.Empty(_mailbox.SeriesAnswered);
        Assert.Equal(string.Empty, _stdout.ToString());
        Assert.Equal(3, result.WouldAnswer);
        Assert.Equal(4, result.NeedAnswer);
        Assert.Equal(60, result.HorizonDays);
        Assert.Equal(20, result.Cap);
        Assert.False(result.OverCap);
        Assert.Null(result.Problem);
        Assert.NotNull(result.Hours);
    }

    [Fact]
    public async Task Preview_RowsMatchDryRunLines()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Inside(), Evening(), WeekendAllDay()]);
        var runner = Runner();

        var preview = await runner.PreviewAsync(CancellationToken.None);
        await runner.RunOnceAsync(true, CancellationToken.None);

        var dryRunLines = _stdout.ToString()
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .ToList();
        var rowLines = preview.Rows.Select(row =>
        {
            var action = row.Action == PreviewAction.Decline ? "decline" : "tentative";
            return row.AllDay
                ? $"{action} {row.Start.InUtc().Date:uuuu-MM-dd} all day"
                : $"{action} {row.Start.InZone(Pacific).LocalDateTime:uuuu-MM-dd HH:mm}";
        }).ToList();
        Assert.Equal(dryRunLines, rowLines);
        Assert.Equal(
            [DecisionReason.AfterHours, DecisionReason.NotWorkingDay, DecisionReason.NotWorkingDay],
            preview.Rows.Select(r => r.Reason));
        Assert.Equal(["Saturday", "Saturday"], preview.Rows.Where(r => r.Day is not null).Select(r => r.Day));
        Assert.Equal("17:00", preview.Rows[0].Time);
    }

    [Fact]
    public async Task Preview_Tentative_ChoosesTentativeRows()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(Evening());

        var result = await Runner(Settings(ResponseAction.Tentative)).PreviewAsync(CancellationToken.None);

        Assert.Equal(PreviewAction.Tentative, Assert.Single(result.Rows).Action);
    }

    [Fact]
    public async Task Preview_HeldInvite_IsWait()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Evening(CreatedBeforeMarker), Weekend()]);

        var result = await Runner().PreviewAsync(CancellationToken.None);

        Assert.Equal([PreviewAction.Wait, PreviewAction.Decline], result.Rows.Select(r => r.Action));
        Assert.Equal(1, result.WouldAnswer);
        Assert.Equal(2, result.NeedAnswer);
    }

    [Fact]
    public async Task Preview_PartlyOutsideIgnored_IsLeaveAlone()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([HalfInside(), Inside()]);

        var result = await Runner().PreviewAsync(CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal(PreviewAction.LeaveAlone, row.Action);
        Assert.Equal(DecisionReason.PartlyOutside, row.Reason);
        Assert.Equal(0, result.WouldAnswer);
        Assert.Equal(2, result.NeedAnswer);
    }

    [Fact]
    public async Task Preview_PartlyOutsideDeclined_IsDecline()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.Add(HalfInside());

        var result = await Runner(Settings(partlyOutside: PartlyOutsidePolicy.Decline)).PreviewAsync(CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal(PreviewAction.Decline, row.Action);
        Assert.Equal(DecisionReason.PartlyOutside, row.Reason);
    }

    [Fact]
    public async Task Preview_InviteInABlock_HasReasonUnavailable()
    {
        WriteMarker(MarkerTime);
        var lunch = new UnavailableBlock(
            new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Monday }, new LocalTime(12, 0), new LocalTime(13, 0));
        _mailbox.Invites.Add(Timed("evt-lunch-3c41", Local(12, 7, 12, 0), Local(12, 7, 12, 30), "Lunch sync", "ana@example.com"));

        var result = await Runner(Settings() with { Unavailable = [lunch] }).PreviewAsync(CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal(DecisionReason.Unavailable, row.Reason);
        Assert.Null(row.Time);
    }

    [Fact]
    public async Task Preview_Series_IsDeclineSeries()
    {
        WriteMarker(MarkerTime);
        var first = new LocalDate(2026, 12, 8);
        _mailbox.Invites.AddRange(Enumerable.Range(0, 60).Select(i => EveningOccurrence(first.PlusDays(i))));

        var result = await Runner().PreviewAsync(CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal(PreviewAction.DeclineSeries, row.Action);
        Assert.True(row.Series);
        Assert.Equal(1, result.WouldAnswer);
        Assert.Empty(_mailbox.SeriesAnswered);
    }

    [Fact]
    public async Task Preview_OverCap_ListsRows_AndFlagsOverCap()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening(), WeekendAllDay()]);

        var result = await Runner(Settings(maxResponsesPerRun: 2)).PreviewAsync(CancellationToken.None);

        Assert.True(result.OverCap);
        Assert.Equal(2, result.Cap);
        Assert.Equal(3, result.WouldAnswer);
        Assert.Equal(3, result.Rows.Count);
        Assert.Null(result.Problem);
        Assert.Empty(_mailbox.Responses);
    }

    [Fact]
    public async Task Preview_SignInExpired_GivesSignInExpired_NoRows()
    {
        _mailbox.HoursError = new DeclineConfigurationException(Constants.SignInExpiredMessage, SignInFailure.Expired);
        _mailbox.Invites.Add(Weekend());

        var result = await Runner().PreviewAsync(CancellationToken.None);

        Assert.Equal(SignInFailure.Expired, result.SignIn);
        Assert.Equal(Constants.SignInExpiredMessage, result.Problem);
        Assert.Empty(result.Rows);
        Assert.Null(result.Hours);
        Assert.Equal(0, result.WouldAnswer);
    }

    [Fact]
    public async Task Preview_InviteReadFails_KeepsHoursAndGivesProblem()
    {
        _mailbox.InvitesError = new DeclineConfigurationException("Outlook could not be reached.");

        var result = await Runner().PreviewAsync(CancellationToken.None);

        Assert.Equal("Outlook could not be reached.", result.Problem);
        Assert.Empty(result.Rows);
        Assert.NotNull(result.Hours);
    }

    [Fact]
    public async Task Preview_DoesNotTouchFirstRunMarker()
    {
        _mailbox.Invites.Add(Weekend());

        await Runner().PreviewAsync(CancellationToken.None);

        Assert.False(File.Exists(MarkerPath));

        WriteMarker(MarkerTime);
        await Runner().PreviewAsync(CancellationToken.None);

        Assert.Equal($"{MarkerTime} {Account}", File.ReadAllText(MarkerPath));
    }

    [Fact]
    public async Task Preview_LogsNoSubjectOrOrganizer()
    {
        WriteMarker(MarkerTime);
        _mailbox.Invites.AddRange([Weekend(), Evening(CreatedBeforeMarker), HalfInside()]);

        await Runner().PreviewAsync(CancellationToken.None);

        var log = _logger.AllText();
        foreach (var invite in _mailbox.Invites)
        {
            Assert.DoesNotContain(invite.EventId, log);
            Assert.DoesNotContain(invite.Subject, log);
            Assert.DoesNotContain(invite.OrganizerAddress, log);
        }
    }
}
