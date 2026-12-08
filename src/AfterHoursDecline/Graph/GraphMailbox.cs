using System.Globalization;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Graph;
using Microsoft.Graph.Me.Events.Item.Decline;
using Microsoft.Graph.Me.Events.Item.TentativelyAccept;
using Microsoft.Graph.Models;
using Microsoft.Graph.Models.ODataErrors;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware.Options;
using NodaTime;
using GraphWorkingHours = Microsoft.Graph.Models.WorkingHours;
using OwnerHours = AfterHoursDecline.Hours.WorkingHours;

namespace AfterHoursDecline.Graph;

public sealed class GraphMailbox : IMailbox
{
    private const string SetWorkingHoursMessage =
        "Your Outlook working hours aren't set. Set your working hours in Outlook (days, start and end time), then run again.";

    private static readonly Dictionary<string, ParsableFactory<IParsable>> ErrorMapping = new()
    {
        [Constants.GraphErrorMappingKey] = ODataError.CreateFromDiscriminatorValue
    };

    private readonly GraphServiceClient _client;
    private readonly Func<Task<string>> _readAccountId;
    private readonly ILogger<GraphMailbox> _logger;

    public GraphMailbox(GraphServiceClient client, Func<Task<string>> readAccountId, ILogger<GraphMailbox> logger)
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
        var page = await _client.Me.CalendarView.GetAsync(request =>
        {
            request.QueryParameters.StartDateTime = FormatUtc(from);
            request.QueryParameters.EndDateTime = FormatUtc(to);
            request.QueryParameters.Top = Constants.GraphPageSize;
            AddReadHeaders(request.Headers);
        }, ct);

        await ForEachEventAsync(
            page,
            nextLink => _client.Me.CalendarView.WithUrl(nextLink).GetAsync(request => AddReadHeaders(request.Headers), ct),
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
        var master = await _client.Me.Events[seriesMasterId].GetAsync(request =>
        {
            request.QueryParameters.Select = Constants.GraphSeriesMasterFields;
            AddReadHeaders(request.Headers);
        }, ct) ?? throw new InvalidDataException("The recurring series could not be read.");
        var seriesEnd = SeriesEnd(master.Recurrence?.Range);
        var readTo = seriesEnd is { } end && end < to ? end : to;

        var instances = new List<Invite>();
        var allPending = true;
        var page = await _client.Me.Events[seriesMasterId].Instances.GetAsync(request =>
        {
            request.QueryParameters.StartDateTime = FormatUtc(from);
            request.QueryParameters.EndDateTime = FormatUtc(readTo);
            request.QueryParameters.Top = Constants.GraphPageSize;
            request.QueryParameters.Select = Constants.GraphSeriesInstanceFields;
            AddReadHeaders(request.Headers);
        }, ct);
        await ForEachEventAsync(
            page,
            nextLink => _client.Me.Events[seriesMasterId].Instances.WithUrl(nextLink)
                .GetAsync(request => AddReadHeaders(request.Headers), ct),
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
        return new SeriesRead(
            master.ChangeKey, GraphInviteMapper.IsStillUnanswered(master), seriesEnd, readTo, instances, allPending);
    }

    private static Instant? SeriesEnd(RecurrenceRange? range)
    {
        if (range?.Type != RecurrenceRangeType.EndDate || range.EndDate is not { } end)
        {
            return null;
        }
        return new LocalDate(end.Year, end.Month, end.Day)
            .PlusDays(Constants.SeriesEndPaddingDays)
            .AtStartOfDayInZone(DateTimeZone.Utc)
            .ToInstant();
    }

    private static async Task ForEachEventAsync(
        EventCollectionResponse? page, Func<string, Task<EventCollectionResponse?>> nextPage, Action<Event> each)
    {
        var seenLinks = new HashSet<string>(StringComparer.Ordinal);
        var pages = 1;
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
            if (!seenLinks.Add(nextLink))
            {
                throw new InvalidDataException("The calendar returned the same next page link twice.");
            }
            if (pages >= Constants.GraphMaxPages)
            {
                throw new InvalidDataException($"The calendar has more than {Constants.GraphMaxPages} pages.");
            }
            pages++;
            page = await nextPage(nextLink);
        }
    }

    public async Task<MailboxHours> ReadWorkingHoursAsync(CancellationToken ct)
    {
        var request = new RequestInformation
        {
            HttpMethod = Method.GET,
            UrlTemplate = Constants.GraphWorkingHoursUrlTemplate
        };
        request.Headers.TryAdd(Constants.GraphAcceptHeader, Constants.GraphJsonContentType);
        var inspection = new HeadersInspectionHandlerOption { InspectResponseHeaders = true };
        request.AddRequestOptions([inspection]);
        var hours = await _client.RequestAdapter.SendAsync(
            request, GraphWorkingHours.CreateFromDiscriminatorValue, ErrorMapping, ct);

        var days = (hours?.DaysOfWeek ?? [])
            .Where(d => d is not null)
            .Select(d => ToIsoDay(d!.Value))
            .ToHashSet();
        if (days.Count == 0 || hours?.StartTime is not { } start || hours.EndTime is not { } end)
        {
            throw new DeclineConfigurationException(SetWorkingHoursMessage);
        }
        var zone = WindowsZoneMapper.Resolve(hours.TimeZone?.Name ?? string.Empty);
        var ownerHours = new OwnerHours(
            days,
            new LocalTime(start.Hour, start.Minute, start.Second),
            new LocalTime(end.Hour, end.Minute, end.Second),
            zone);
        return new MailboxHours(ownerHours, ServerTime(inspection.ResponseHeaders));
    }

    private static Instant? ServerTime(RequestHeaders headers)
    {
        if (!headers.TryGetValue(Constants.GraphDateHeader, out var values))
        {
            return null;
        }
        var parsed = DateTimeOffset.TryParse(
            values.FirstOrDefault(),
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var date);
        return parsed ? Instant.FromDateTimeOffset(date) : null;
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
            var current = await _client.Me.Events[eventId].GetAsync(request =>
            {
                request.QueryParameters.Select = checkFields;
                AddReadHeaders(request.Headers);
            }, ct);
            if (current is null || !stillToAnswer(current))
            {
                return ResponseOutcome.Changed;
            }
            await PostAnswerAsync(eventId, decision, message, ct);
            return ResponseOutcome.Sent;
        }
        catch (ODataError ex)
            when (string.Equals(ex.Error?.Code, Constants.GraphItemNotFoundCode, StringComparison.OrdinalIgnoreCase))
        {
            return ResponseOutcome.Gone;
        }
    }

    private async Task PostAnswerAsync(string eventId, Decision decision, string? message, CancellationToken ct)
    {
        var comment = string.IsNullOrWhiteSpace(message) ? null : message;
        switch (decision)
        {
            case Decision.Decline:
                var decline = new DeclinePostRequestBody { SendResponse = true };
                if (comment is not null)
                {
                    decline.Comment = comment;
                }
                await _client.Me.Events[eventId].Decline.PostAsync(decline, cancellationToken: ct);
                break;
            case Decision.Tentative:
                var tentative = new TentativelyAcceptPostRequestBody { SendResponse = true };
                if (comment is not null)
                {
                    tentative.Comment = comment;
                }
                await _client.Me.Events[eventId].TentativelyAccept.PostAsync(tentative, cancellationToken: ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(decision), decision, null);
        }
    }

    private static IsoDayOfWeek ToIsoDay(DayOfWeekObject day) => day switch
    {
        DayOfWeekObject.Monday => IsoDayOfWeek.Monday,
        DayOfWeekObject.Tuesday => IsoDayOfWeek.Tuesday,
        DayOfWeekObject.Wednesday => IsoDayOfWeek.Wednesday,
        DayOfWeekObject.Thursday => IsoDayOfWeek.Thursday,
        DayOfWeekObject.Friday => IsoDayOfWeek.Friday,
        DayOfWeekObject.Saturday => IsoDayOfWeek.Saturday,
        DayOfWeekObject.Sunday => IsoDayOfWeek.Sunday,
        _ => throw new ArgumentOutOfRangeException(nameof(day), day, null)
    };

    private static void AddReadHeaders(RequestHeaders headers) =>
        headers.Add(Constants.GraphPreferHeader, Constants.GraphPreferUtc);

    private static string FormatUtc(Instant instant) =>
        instant.ToDateTimeUtc().ToString(Constants.GraphDateTimeFormat, CultureInfo.InvariantCulture);
}
