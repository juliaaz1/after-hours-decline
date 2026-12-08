using System.Globalization;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using Microsoft.Extensions.Logging;
using NodaTime;
using OwnerHours = AfterHoursDecline.Hours.WorkingHours;

namespace AfterHoursDecline.Graph;

public sealed class GraphMailbox : IMailbox
{
    private const string SetWorkingHoursMessage =
        "Your Outlook working hours aren't set. Set your working hours in Outlook (days, start and end time), then run again.";

    private readonly GraphClient _client;
    private readonly Func<Task<string>> _readAccountId;
    private readonly ILogger<GraphMailbox> _logger;

    public GraphMailbox(GraphClient client, Func<Task<string>> readAccountId, ILogger<GraphMailbox> logger)
    {
        _client = client;
        _readAccountId = readAccountId;
        _logger = logger;
    }

    public Task<string> ReadAccountIdAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return _readAccountId();
    }

    public async Task<PendingInvites> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct)
    {
        var invites = new List<Invite>();
        var seriesNotAllPending = new HashSet<string>(StringComparer.Ordinal);
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var total = 0;
        var skipped = 0;
        var firstPage = Constants.GraphCalendarViewPath + Query(WindowQuery(from, to), TopQuery());

        await ForEachEventAsync(
            firstPage,
            ct,
            e =>
            {
                total++;
                var invite = GraphInviteMapper.Map(e);
                var pending = invite is not null && GraphInviteMapper.IsPendingInvite(e);
                if (invite is null)
                {
                    skipped++;
                }
                else if (seenIds.Add(invite.EventId) && pending)
                {
                    invites.Add(invite);
                }
                if (!pending && !string.IsNullOrEmpty(e.SeriesMasterId))
                {
                    seriesNotAllPending.Add(e.SeriesMasterId);
                }
            });

        if (total > 0 && skipped == total)
        {
            throw new InvalidDataException($"None of the {total} calendar items could be read.");
        }
        _logger.LogInformation("Read {Count} pending invites, skipped {Skipped} unreadable items", invites.Count, skipped);
        return new PendingInvites(invites, seriesNotAllPending);
    }

    public async Task<SeriesRead> ReadSeriesAsync(string seriesMasterId, Instant from, Instant to, CancellationToken ct)
    {
        var master = (await _client.GetInUtcAsync(
            EventPath(seriesMasterId) + Query(SelectQuery(Constants.GraphSeriesMasterFields)),
            GraphJsonContext.Default.Event,
            ct)).Value ?? throw new InvalidDataException("The recurring series could not be read.");

        var instances = new List<Invite>();
        var allPending = true;
        var firstPage = EventPath(seriesMasterId) + Constants.GraphInstancesSegment
            + Query(WindowQuery(from, to), SelectQuery(Constants.GraphSeriesInstanceFields), TopQuery());
        await ForEachEventAsync(
            firstPage,
            ct,
            e =>
            {
                var instance = GraphInviteMapper.Map(e);
                if (instance is null || !GraphInviteMapper.IsPendingInvite(e))
                {
                    allPending = false;
                }
                else
                {
                    instances.Add(instance);
                }
            });
        return new SeriesRead(master.ChangeKey, GraphInviteMapper.IsStillUnanswered(master), instances, allPending);
    }

    private async Task ForEachEventAsync(string firstPage, CancellationToken ct, Action<Event> each)
    {
        var seenLinks = new HashSet<string>(StringComparer.Ordinal);
        var pages = 1;
        var page = await ReadPageAsync(firstPage, ct);
        while (page is not null)
        {
            foreach (var e in page.Value ?? [])
            {
                each(e);
            }
            var nextLink = page.OdataNextLink;
            if (string.IsNullOrEmpty(nextLink))
            {
                break;
            }
            if (!IsGraphLink(nextLink))
            {
                throw new InvalidDataException("The calendar returned a next page link outside Microsoft Graph.");
            }
            if (!seenLinks.Add(nextLink))
            {
                throw new InvalidDataException("The calendar returned the same next page link twice.");
            }
            if (pages >= Constants.GraphMaxPages)
            {
                throw new InvalidDataException($"The calendar has more than {Constants.GraphMaxPages} pages.");
            }
            pages++;
            page = await ReadPageAsync(nextLink, ct);
        }
    }

    private static bool IsGraphLink(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, Constants.GraphHost, StringComparison.OrdinalIgnoreCase);

    private async Task<EventCollectionResponse?> ReadPageAsync(string url, CancellationToken ct) =>
        (await _client.GetInUtcAsync(url, GraphJsonContext.Default.EventCollectionResponse, ct)).Value;

    public async Task<MailboxHours> ReadWorkingHoursAsync(CancellationToken ct)
    {
        var response = await _client.GetAsync(
            Constants.GraphWorkingHoursPath, GraphJsonContext.Default.MailboxWorkingHours, ct);
        var hours = response.Value;

        var days = (hours?.DaysOfWeek ?? [])
            .Where(d => d is not null)
            .Select(d => ToIsoDay(d!.Value))
            .ToHashSet();
        if (days.Count == 0 || ParseTime(hours?.StartTime) is not { } start || ParseTime(hours?.EndTime) is not { } end)
        {
            throw new DeclineConfigurationException(SetWorkingHoursMessage);
        }
        var zone = WindowsZoneMapper.Resolve(hours?.TimeZone?.Name ?? string.Empty);
        var ownerHours = new OwnerHours(days, start, end, zone);
        return new MailboxHours(ownerHours, ServerTime(response.Date));
    }

    private static LocalTime? ParseTime(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? new LocalTime(time.Hour, time.Minute, time.Second)
            : null;

    private static Instant? ServerTime(string? date)
    {
        var parsed = DateTimeOffset.TryParse(
            date,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var value);
        return parsed ? Instant.FromDateTimeOffset(value) : null;
    }

    public Task<ResponseOutcome> RespondAsync(Invite invite, Decision decision, string? message, CancellationToken ct) =>
        CheckThenAnswerAsync(
            invite.EventId,
            Constants.GraphInviteCheckFields,
            e => GraphInviteMapper.IsUnchanged(e, invite),
            decision,
            message,
            ct);

    public Task<ResponseOutcome> RespondToSeriesAsync(
        string seriesMasterId, string changeKey, Decision decision, string? message, CancellationToken ct) =>
        CheckThenAnswerAsync(
            seriesMasterId,
            Constants.GraphSeriesCheckFields,
            e => GraphInviteMapper.IsStillUnanswered(e)
                && !string.IsNullOrEmpty(changeKey)
                && string.Equals(e.ChangeKey, changeKey, StringComparison.Ordinal),
            decision,
            message,
            ct);

    private async Task<ResponseOutcome> CheckThenAnswerAsync(
        string eventId,
        string[] checkFields,
        Func<Event, bool> stillToAnswer,
        Decision decision,
        string? message,
        CancellationToken ct)
    {
        if (decision is not (Decision.Decline or Decision.Tentative))
        {
            throw new ArgumentOutOfRangeException(nameof(decision), decision, null);
        }
        try
        {
            var current = (await _client.GetInUtcAsync(
                EventPath(eventId) + Query(SelectQuery(checkFields)),
                GraphJsonContext.Default.Event,
                ct)).Value;
            if (current is null || !stillToAnswer(current))
            {
                return ResponseOutcome.Changed;
            }
            await PostAnswerAsync(eventId, decision, message, ct);
            return ResponseOutcome.Sent;
        }
        catch (ODataError ex)
            when (ex.ResponseStatusCode == Constants.GraphNotFoundStatus
                && string.Equals(ex.Error?.Code, Constants.GraphItemNotFoundCode, StringComparison.OrdinalIgnoreCase))
        {
            return ResponseOutcome.Gone;
        }
    }

    private Task PostAnswerAsync(string eventId, Decision decision, string? message, CancellationToken ct)
    {
        var action = decision switch
        {
            Decision.Decline => Constants.GraphDeclineSegment,
            Decision.Tentative => Constants.GraphTentativeSegment,
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, null)
        };
        var body = new AnswerBody
        {
            Comment = string.IsNullOrWhiteSpace(message) ? null : message,
            SendResponse = true
        };
        return _client.PostAsync(EventPath(eventId) + action, body, GraphJsonContext.Default.AnswerBody, ct);
    }

    private static IsoDayOfWeek ToIsoDay(GraphDayOfWeek day) => day switch
    {
        GraphDayOfWeek.Monday => IsoDayOfWeek.Monday,
        GraphDayOfWeek.Tuesday => IsoDayOfWeek.Tuesday,
        GraphDayOfWeek.Wednesday => IsoDayOfWeek.Wednesday,
        GraphDayOfWeek.Thursday => IsoDayOfWeek.Thursday,
        GraphDayOfWeek.Friday => IsoDayOfWeek.Friday,
        GraphDayOfWeek.Saturday => IsoDayOfWeek.Saturday,
        GraphDayOfWeek.Sunday => IsoDayOfWeek.Sunday,
        _ => throw new ArgumentOutOfRangeException(nameof(day), day, null)
    };

    private static string EventPath(string eventId) => Constants.GraphEventsPath + Uri.EscapeDataString(eventId);

    private static string Query(params string[] parts) => "?" + string.Join('&', parts);

    private static string WindowQuery(Instant from, Instant to) =>
        $"{Constants.GraphEndDateTimeParam}={Uri.EscapeDataString(FormatUtc(to))}"
        + $"&{Constants.GraphStartDateTimeParam}={Uri.EscapeDataString(FormatUtc(from))}";

    private static string SelectQuery(string[] fields) =>
        $"{Constants.GraphSelectParam}={string.Join(',', fields.Select(Uri.EscapeDataString))}";

    private static string TopQuery() => $"{Constants.GraphTopParam}={Constants.GraphPageSize}";

    private static string FormatUtc(Instant instant) =>
        instant.ToDateTimeUtc().ToString(Constants.GraphDateTimeFormat, CultureInfo.InvariantCulture);
}
