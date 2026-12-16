using System.Net;
using System.Text.Json;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Graph;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class GraphMailboxTests
{
    private static readonly Instant From = Instant.FromUtc(2026, 12, 7, 17, 0);
    private static readonly Instant To = Instant.FromUtc(2027, 2, 5, 17, 0);

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private sealed record MailboxUnderTest(GraphMailbox Mailbox, FakeHttpHandler Handler, CapturingLogger<GraphMailbox> Logger);

    private static MailboxUnderTest Create(Func<HttpRequestMessage, string?, FakeResponse>? respond = null)
    {
        var handler = new FakeHttpHandler(respond ?? ((request, _) =>
            request.Method != HttpMethod.Get ? FakeResponse.Accepted()
            : request.RequestUri!.AbsolutePath.StartsWith("/v1.0/me/events/") ? FakeResponse.Ok(EventCheck())
            : FakeResponse.Ok(request.RequestUri.Query.Contains("skiptoken")
                ? Fixture("graph-invites-page2.json")
                : Fixture("graph-invites-page1.json"))));
        var client = new GraphClient(new HttpClient(handler));
        var logger = new CapturingLogger<GraphMailbox>();
        return new MailboxUnderTest(new GraphMailbox(client, () => Task.FromResult(AccountId), logger), handler, logger);
    }

    private const string AccountId = "uid1.utid";

    private static Dictionary<string, JsonElement> BodyProperties(JsonDocument json) =>
        json.RootElement.EnumerateObject().ToDictionary(p => p.Name.ToLowerInvariant(), p => p.Value.Clone());

    private static FakeResponse WorkingHoursJson(string json) => FakeResponse.Ok(json);

    private static void AssertNoInviteData(string text)
    {
        Assert.NotEqual(nameof(InvalidDataException), text);
        foreach (var value in new[] { "evt-1", "no-end", "Planning", "No id", "No end", "example.com", "skiptoken", "2026-12" })
        {
            Assert.DoesNotContain(value, text);
        }
    }

    [Fact]
    public async Task ReadAccountId_ReturnsTheSignedInAccountWithoutCallingGraph()
    {
        var (mailbox, handler, _) = Create();

        Assert.Equal(AccountId, await mailbox.ReadAccountIdAsync(CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task ReadPendingInvites_KeepsOnlyUnansweredInvitesFromOthers()
    {
        var (mailbox, _, _) = Create();

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.Equal(["inv-pending", "occurrence-notresponded"], invites.Select(i => i.EventId));
    }

    [Fact]
    public async Task ReadPendingInvites_FollowsNextLinkWithUtcPreferOnEveryPage()
    {
        var (mailbox, handler, _) = Create();

        await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("skiptoken=page2", handler.Requests[1].Url.Query);
        foreach (var request in handler.Requests)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains("outlook.timezone=\"UTC\"", string.Join(",", request.Headers["Prefer"]));
        }
    }

    [Fact]
    public async Task ReadPendingInvites_SendsWindowAndTopWithoutSelect()
    {
        var (mailbox, handler, _) = Create();

        await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        var first = handler.Requests[0];
        Assert.Equal("/v1.0/me/calendarView", first.Url.AbsolutePath);
        var query = Uri.UnescapeDataString(first.Url.Query);
        Assert.Contains("startDateTime=2026-12-07T17:00:00", query);
        Assert.Contains("endDateTime=2027-02-05T17:00:00", query);
        Assert.Contains("$top=200", query);
        Assert.DoesNotContain("$select", query);
    }

    [Fact]
    public async Task ReadPendingInvites_SameIdOnTwoPages_KeepsTheFirst()
    {
        var (mailbox, _, _) = Create();

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        var invite = Assert.Single(invites, i => i.EventId == "inv-pending");
        Assert.Equal("Quarterly budget review", invite.Subject);
        Assert.Equal(Instant.FromUtc(2026, 12, 12, 15, 30), invite.Start);
    }

    [Fact]
    public async Task Run_SameIdOnTwoPages_SendsOneResponse()
    {
        var (mailbox, handler, _) = Create((request, _) =>
            request.Method != HttpMethod.Get ? FakeResponse.Accepted()
            : request.RequestUri!.AbsolutePath.EndsWith("/workingHours") ? FakeResponse.Ok(Fixture("graph-working-hours.json"))
            : request.RequestUri.AbsolutePath.StartsWith("/v1.0/me/events/") ? FakeResponse.Ok(EventCheck())
            : FakeResponse.Ok(request.RequestUri.Query.Contains("skiptoken")
                ? Fixture("graph-invites-page2.json")
                : Fixture("graph-invites-page1.json")));
        var settings = new DeclineSettings(
            60, 5, ResponseAction.Decline, PartlyOutsidePolicy.Ignore, null, true, 20, new AllowList([], [], []));
        var runner = new DeclineRunner(
            mailbox,
            new InviteDecider(settings),
            settings,
            new FirstRunMarker(Path.Combine(Path.GetTempPath(), "ahd-unused", Guid.NewGuid().ToString("N"))),
            new FakeClock(From),
            new StringWriter(),
            new CapturingLogger<DeclineRunner>());

        var result = await runner.RunOnceAsync(false, CancellationToken.None);

        Assert.Equal(new RunResult(1, 0, 0, false), result with { Hours = null });
        var post = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal("/v1.0/me/events/inv-pending/decline", post.Url.AbsolutePath);
    }

    private static string OneInvitePage(string? nextLink)
    {
        var link = nextLink is null ? string.Empty : $"\"@odata.nextLink\": \"{nextLink}\",";
        return $$"""
            {
              {{link}}
              "value": [
                {
                  "id": "evt-1",
                  "subject": "Planning",
                  "start": { "dateTime": "2026-12-12T15:30:00.0000000", "timeZone": "UTC" },
                  "end": { "dateTime": "2026-12-12T16:00:00.0000000", "timeZone": "UTC" },
                  "isAllDay": false,
                  "isOrganizer": false,
                  "isCancelled": false,
                  "createdDateTime": "2026-12-05T10:00:00Z",
                  "responseStatus": { "response": "notResponded" },
                  "organizer": { "emailAddress": { "address": "pat@example.com" } }
                }
              ]
            }
            """;
    }

    [Fact]
    public async Task ReadPendingInvites_RepeatedNextLink_Throws()
    {
        var (mailbox, handler, _) = Create((_, _) =>
            FakeResponse.Ok(OneInvitePage("https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=same")));

        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        AssertNoInviteData(ErrorText.Describe(invalid));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("https://example.com/v1.0/me/calendarView?$skiptoken=p2")]
    [InlineData("http://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2")]
    [InlineData("https://graph.microsoft.com.example.com/v1.0/me/calendarView?$skiptoken=p2")]
    [InlineData("/v1.0/me/calendarView?$skiptoken=p2")]
    [InlineData("me/calendarView?$skiptoken=p2")]
    public async Task ReadPendingInvites_NextLinkOutsideGraph_ThrowsWithoutFollowingIt(string nextLink)
    {
        var (mailbox, handler, _) = Create((_, _) => FakeResponse.Ok(OneInvitePage(nextLink)));

        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        AssertNoInviteData(ErrorText.Describe(invalid));
        Assert.DoesNotContain("example.com", invalid.Message);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("{ \"href\": \"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2\" }")]
    [InlineData("[\"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2\"]")]
    public async Task ReadPendingInvites_NextLinkThatIsNotText_ThrowsAndAnswersNothing(string nextLink)
    {
        var page = OneInvitePage(null).Replace("\"value\":", $"\"@odata.nextLink\": {nextLink}, \"value\":");
        var (mailbox, handler, _) = Create((_, _) => FakeResponse.Ok(page));

        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        AssertNoInviteData(ErrorText.Describe(invalid));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ReadPendingInvites_NullNextLink_IsTheLastPage()
    {
        var page = OneInvitePage(null).Replace("\"value\":", "\"@odata.nextLink\": null, \"value\":");
        var (mailbox, handler, _) = Create((_, _) => FakeResponse.Ok(page));

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.Single(invites);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ReadPendingInvites_NextLinkWithUpperCaseGraphHost_IsFollowed()
    {
        var (mailbox, handler, _) = Create((request, _) => FakeResponse.Ok(OneInvitePage(
            request.RequestUri!.Query.Contains("skiptoken") ? null : "https://GRAPH.microsoft.com/v1.0/me/calendarView?$skiptoken=p2")));

        await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task ReadPendingInvites_MoreThanMaxPages_Throws()
    {
        var page = 0;
        var (mailbox, handler, _) = Create((_, _) =>
        {
            page++;
            return FakeResponse.Ok(OneInvitePage($"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p{page}"));
        });

        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        AssertNoInviteData(ErrorText.Describe(invalid));
        Assert.Equal(50, Constants.GraphMaxPages);
        Assert.Equal(Constants.GraphMaxPages, handler.Requests.Count);
    }

    [Fact]
    public async Task ReadPendingInvites_ExactlyMaxPages_Succeeds()
    {
        var page = 0;
        var (mailbox, handler, _) = Create((_, _) =>
        {
            page++;
            return FakeResponse.Ok(OneInvitePage(
                page < Constants.GraphMaxPages ? $"https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p{page}" : null));
        });

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.Single(invites);
        Assert.Equal(Constants.GraphMaxPages, handler.Requests.Count);
    }

    [Fact]
    public async Task ReadPendingInvites_MalformedItem_IsSkippedAndCounted()
    {
        var (mailbox, _, logger) = Create();

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.DoesNotContain(invites, i => i.EventId == "malformed-start");
        var entry = Assert.Single(logger.Entries);
        Assert.Contains(entry.Values, v => v.Key == "Skipped" && Equals(v.Value, 1));
        Assert.Contains(entry.Values, v => v.Key == "Count" && Equals(v.Value, 2));
    }

    [Fact]
    public async Task ReadPendingInvites_EveryItemMalformed_Throws()
    {
        var (mailbox, _, _) = Create((_, _) => FakeResponse.Ok(Fixture("graph-invites-all-malformed.json")));

        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        AssertNoInviteData(ErrorText.Describe(invalid));
    }

    private static string PendingEvent(string id, string field = "", string value = "") =>
        $$"""
            {
              "id": "{{id}}",
              "subject": "Planning",
              "seriesMasterId": "series-{{id}}",
              "start": { "dateTime": "2026-12-12T15:30:00.0000000", "timeZone": "UTC" },
              "end": { "dateTime": "2026-12-12T16:00:00.0000000", "timeZone": "UTC" },
              "isAllDay": false,
              "isOrganizer": false,
              "isCancelled": false,
              "createdDateTime": "2026-12-05T10:00:00Z",
              "responseStatus": { "response": "notResponded" },
              "organizer": { "emailAddress": { "address": "pat@example.com" } }
              {{(field.Length == 0 ? string.Empty : $", \"{field}\": {value}")}}
            }
            """;

    [Fact]
    public async Task ReadPendingInvites_ItemsOfTheWrongKind_AreSkippedAsUnreadableAndNeverAnswered()
    {
        var page = "{ \"value\": [" + string.Join(",",
            "null",
            "5",
            PendingEvent("organizer-text", "organizer", "\"x\""),
            PendingEvent("address-number", "organizer", "{ \"emailAddress\": 5 }"),
            PendingEvent("start-number", "start", "5"),
            PendingEvent("status-text", "responseStatus", "\"x\""),
            PendingEvent("good")) + "] }";
        var (mailbox, handler, logger) = Create((request, _) => request.Method == HttpMethod.Get
            ? FakeResponse.Ok(page)
            : FakeResponse.Accepted());

        var read = await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        Assert.Equal(["good"], read.Invites.Select(i => i.EventId));
        var entry = Assert.Single(logger.Entries);
        Assert.Contains(entry.Values, v => v.Key == "Skipped" && Equals(v.Value, 5));
        Assert.Contains(entry.Values, v => v.Key == "Count" && Equals(v.Value, 1));
        Assert.Equal(
            ["series-address-number", "series-organizer-text", "series-start-number", "series-status-text"],
            read.SeriesNotAllPending.Order());
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task ReadPendingInvites_OnlyNullItems_ReturnsNothing()
    {
        var (mailbox, _, _) = Create((_, _) => FakeResponse.Ok("""{ "value": [null, null] }"""));

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.Empty(invites);
    }

    [Fact]
    public async Task ReadPendingInvites_EmptyCalendar_ReturnsNothing()
    {
        var (mailbox, _, _) = Create((_, _) => FakeResponse.Ok("""{ "value": [] }"""));

        var invites = (await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None)).Invites;

        Assert.Empty(invites);
    }

    private static string SeriesOccurrence(string id, string seriesMasterId, string response, bool cancelled = false, string start = "2026-12-08T15:00:00.0000000") =>
        $$"""
            {
              "id": "{{id}}",
              "seriesMasterId": "{{seriesMasterId}}",
              "type": "occurrence",
              "subject": "Morning standup",
              "start": { "dateTime": "{{start}}", "timeZone": "UTC" },
              "end": { "dateTime": "2026-12-08T15:30:00.0000000", "timeZone": "UTC" },
              "isAllDay": false,
              "isOrganizer": false,
              "isCancelled": {{(cancelled ? "true" : "false")}},
              "createdDateTime": "2026-12-05T10:00:00Z",
              "responseStatus": { "response": "{{response}}" },
              "organizer": { "emailAddress": { "address": "pat@example.com" } }
            }
            """;

    [Fact]
    public async Task ReadPendingInvites_SeriesWithAnOccurrenceThatIsNotPending_IsReported()
    {
        var page = "{ \"value\": [" + string.Join(",",
            SeriesOccurrence("a-1", "series-a", "notResponded"),
            SeriesOccurrence("a-2", "series-a", "accepted"),
            SeriesOccurrence("b-1", "series-b", "notResponded"),
            SeriesOccurrence("c-1", "series-c", "notResponded", start: "not a date"),
            SeriesOccurrence("c-2", "series-c", "notResponded"),
            SeriesOccurrence("d-1", "series-d", "notResponded", cancelled: true),
            SeriesOccurrence("d-2", "series-d", "notResponded")) + "] }";
        var (mailbox, _, _) = Create((_, _) => FakeResponse.Ok(page));

        var read = await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        Assert.Equal(["a-1", "b-1", "c-2", "d-2"], read.Invites.Select(i => i.EventId));
        Assert.All(read.Invites, i => Assert.Equal(InviteType.Occurrence, i.Type));
        Assert.Equal(["series-a", "series-c", "series-d"], read.SeriesNotAllPending.Order());
    }

    [Fact]
    public async Task ReadPendingInvites_GraphError_Throws()
    {
        var (mailbox, _, _) = Create((_, _) => new FakeResponse(
            HttpStatusCode.Forbidden,
            """{ "error": { "code": "ErrorAccessDenied", "message": "Access is denied." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None));
        Assert.Equal(403, ex.ResponseStatusCode);
    }

    [Fact]
    public async Task ReadPendingInvites_LogsCarryNoSubjectsOrganizersOrIds()
    {
        var (mailbox, _, logger) = Create();

        await mailbox.ReadPendingInvitesAsync(From, To, CancellationToken.None);

        var text = logger.AllText();
        Assert.DoesNotContain("Quarterly", text);
        Assert.DoesNotContain("Weekend offsite", text);
        Assert.DoesNotContain("example.com", text);
        Assert.DoesNotContain("inv-pending", text);
        Assert.DoesNotContain("occurrence-notresponded", text);
        Assert.DoesNotContain("malformed-start", text);
    }

    [Fact]
    public async Task ReadWorkingHours_WindowsZone_MapsDaysTimesAndZone()
    {
        var (mailbox, handler, _) = Create((_, _) => WorkingHoursJson(Fixture("graph-working-hours.json")));

        var hours = (await mailbox.ReadWorkingHoursAsync(CancellationToken.None)).Hours;

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/v1.0/me/mailboxSettings/workingHours", request.Url.AbsolutePath);
        Assert.Equal(
            [IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday],
            hours.Days.Order());
        Assert.Equal(new LocalTime(8, 0), hours.Start);
        Assert.Equal(new LocalTime(17, 0), hours.End);
        Assert.Equal("America/Los_Angeles", hours.Zone.Id);
    }

    private static GraphMailbox CreateWithGraphMiddleware(FakeHttpHandler handler) =>
        new(
            new GraphClient(GraphClient.CreateHttpClient(
                new FakeTokenProvider(), handler, TimeProvider.System, (_, _) => Task.CompletedTask)),
            () => Task.FromResult(AccountId),
            new CapturingLogger<GraphMailbox>());

    [Fact]
    public async Task ReadWorkingHours_ReturnsServerTimeFromTheDateHeader()
    {
        var date = new DateTimeOffset(2026, 12, 7, 17, 0, 5, TimeSpan.Zero);
        var mailbox = CreateWithGraphMiddleware(new FakeHttpHandler((_, _) =>
            FakeResponse.Ok(Fixture("graph-working-hours.json")) with { Date = date }));

        var read = await mailbox.ReadWorkingHoursAsync(CancellationToken.None);

        Assert.Equal(Instant.FromDateTimeOffset(date), read.ServerTime);
        Assert.Equal("America/Los_Angeles", read.Hours.Zone.Id);
    }

    [Fact]
    public async Task ReadWorkingHours_NoDateHeader_HasNoServerTime()
    {
        var mailbox = CreateWithGraphMiddleware(new FakeHttpHandler((_, _) =>
            FakeResponse.Ok(Fixture("graph-working-hours.json"))));

        var read = await mailbox.ReadWorkingHoursAsync(CancellationToken.None);

        Assert.Null(read.ServerTime);
    }

    [Theory]
    [InlineData("""{ "daysOfWeek": [], "startTime": "08:00:00.0000000", "endTime": "17:00:00.0000000", "timeZone": { "name": "UTC" } }""")]
    [InlineData("""{ "startTime": "08:00:00.0000000", "endTime": "17:00:00.0000000", "timeZone": { "name": "UTC" } }""")]
    public async Task ReadWorkingHours_NoDays_TellsOwnerToSetWorkingHoursInOutlook(string json)
    {
        var (mailbox, _, _) = Create((_, _) => WorkingHoursJson(json));

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            mailbox.ReadWorkingHoursAsync(CancellationToken.None));
        Assert.Contains("working hours in Outlook", ex.Message);
    }

    [Theory]
    [InlineData("""{ "daysOfWeek": ["monday"], "endTime": "17:00:00.0000000", "timeZone": { "name": "UTC" } }""")]
    [InlineData("""{ "daysOfWeek": ["monday"], "startTime": "08:00:00.0000000", "timeZone": { "name": "UTC" } }""")]
    public async Task ReadWorkingHours_NoStartOrEnd_TellsOwnerToSetWorkingHoursInOutlook(string json)
    {
        var (mailbox, _, _) = Create((_, _) => WorkingHoursJson(json));

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            mailbox.ReadWorkingHoursAsync(CancellationToken.None));
        Assert.Contains("working hours in Outlook", ex.Message);
    }

    [Fact]
    public async Task ReadWorkingHours_UnreadableTime_TellsOwnerToSetWorkingHoursInOutlook()
    {
        var (mailbox, _, _) = Create((_, _) => WorkingHoursJson(
            """{ "daysOfWeek": ["monday"], "startTime": "08:00:00.0000000", "endTime": "25:00:00", "timeZone": { "name": "UTC" } }"""));

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            mailbox.ReadWorkingHoursAsync(CancellationToken.None));
        Assert.Contains("working hours in Outlook", ex.Message);
    }

    [Fact]
    public async Task ReadWorkingHours_UnknownDay_IsLeftOut()
    {
        var (mailbox, _, _) = Create((_, _) => WorkingHoursJson(
            """{ "daysOfWeek": ["monday", "funday"], "startTime": "08:00:00.0000000", "endTime": "17:00:00.0000000", "timeZone": { "name": "UTC" } }"""));

        var hours = (await mailbox.ReadWorkingHoursAsync(CancellationToken.None)).Hours;

        Assert.Equal([IsoDayOfWeek.Monday], hours.Days);
        Assert.Equal(new LocalTime(8, 0), hours.Start);
    }

    [Fact]
    public async Task ReadWorkingHours_GraphError_ThrowsODataError()
    {
        var (mailbox, _, _) = Create((_, _) => new FakeResponse(
            HttpStatusCode.Forbidden,
            """{ "error": { "code": "ErrorAccessDenied", "message": "Access is denied." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() => mailbox.ReadWorkingHoursAsync(CancellationToken.None));
        Assert.Equal(403, ex.ResponseStatusCode);
    }

    private static readonly Invite EventOne = new(
        "evt-1",
        Instant.FromUtc(2026, 12, 12, 15, 30),
        Instant.FromUtc(2026, 12, 12, 16, 0),
        false,
        null,
        null,
        "Planning",
        "pat@example.com",
        Instant.FromUtc(2026, 12, 5, 10, 0));

    private static readonly Invite AllDayOne = new(
        "evt-1",
        Instant.FromUtc(2026, 12, 12, 0, 0),
        Instant.FromUtc(2026, 12, 14, 0, 0),
        true,
        new LocalDate(2026, 12, 12),
        new LocalDate(2026, 12, 14),
        "Planning",
        "pat@example.com",
        Instant.FromUtc(2026, 12, 5, 10, 0));

    private static string EventCheck(
        string response = "notResponded",
        string start = "2026-12-12T15:30:00.0000000",
        string end = "2026-12-12T16:00:00.0000000",
        bool cancelled = false,
        bool allDay = false) =>
        $$"""
            {
              "responseStatus": { "response": "{{response}}" },
              "start": { "dateTime": "{{start}}", "timeZone": "UTC" },
              "end": { "dateTime": "{{end}}", "timeZone": "UTC" },
              "isAllDay": {{(allDay ? "true" : "false")}},
              "isCancelled": {{(cancelled ? "true" : "false")}}
            }
            """;

    private static MailboxUnderTest CreateForAnswer(string eventJson, HttpStatusCode postStatus = HttpStatusCode.Accepted) =>
        Create((request, _) => request.Method == HttpMethod.Get
            ? FakeResponse.Ok(eventJson)
            : postStatus == HttpStatusCode.Accepted
                ? FakeResponse.Accepted()
                : new FakeResponse(postStatus, """{ "error": { "code": "ErrorItemNotFound", "message": "Not found." } }"""));

    [Fact]
    public async Task Respond_DeclineWithMessage_PostsCommentAndSendResponse()
    {
        var (mailbox, handler, _) = Create();

        var outcome = await mailbox.RespondAsync(EventOne, Decision.Decline, "Outside my hours.", CancellationToken.None);

        Assert.Equal(ResponseOutcome.Sent, outcome);
        var request = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal("/v1.0/me/events/evt-1/decline", request.Url.AbsolutePath);
        using var json = JsonDocument.Parse(request.Body!);
        var body = BodyProperties(json);
        Assert.Equal(["comment", "sendresponse"], body.Keys.Order());
        Assert.Equal("Outside my hours.", body["comment"].GetString());
        Assert.True(body["sendresponse"].GetBoolean());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Respond_TentativeWithoutMessage_OmitsComment(string? message)
    {
        var (mailbox, handler, _) = Create();

        await mailbox.RespondAsync(EventOne, Decision.Tentative, message, CancellationToken.None);

        var request = Assert.Single(handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal("/v1.0/me/events/evt-1/tentativelyAccept", request.Url.AbsolutePath);
        using var json = JsonDocument.Parse(request.Body!);
        var body = BodyProperties(json);
        Assert.Equal(["sendresponse"], body.Keys);
        Assert.True(body["sendresponse"].GetBoolean());
    }

    [Fact]
    public async Task Respond_OccurrenceId_ChecksAndPostsToThatOccurrence()
    {
        var (mailbox, handler, _) = Create();
        const string occurrenceId = "AAMkAGI2THVSAAA=_occurrence_20261212";

        await mailbox.RespondAsync(EventOne with { EventId = occurrenceId }, Decision.Decline, null, CancellationToken.None);

        Assert.Equal(
            [$"/v1.0/me/events/{occurrenceId}", $"/v1.0/me/events/{occurrenceId}/decline"],
            handler.Requests.Select(r => Uri.UnescapeDataString(r.Url.AbsolutePath)));
    }

    [Fact]
    public async Task Respond_ReadsTheEventAgainInUtcBeforePosting()
    {
        var (mailbox, handler, _) = Create();

        await mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None);

        Assert.Equal([HttpMethod.Get, HttpMethod.Post], handler.Requests.Select(r => r.Method));
        var check = handler.Requests[0];
        Assert.Equal("/v1.0/me/events/evt-1", check.Url.AbsolutePath);
        var query = Uri.UnescapeDataString(check.Url.Query);
        foreach (var field in new[] { "responseStatus", "start", "end", "isCancelled", "isAllDay" })
        {
            Assert.Contains(field, query);
        }
        Assert.Contains("outlook.timezone=\"UTC\"", string.Join(",", check.Headers["Prefer"]));
    }

    [Theory]
    [InlineData("accepted", "2026-12-12T15:30:00.0000000", "2026-12-12T16:00:00.0000000", false)]
    [InlineData("tentativelyAccepted", "2026-12-12T15:30:00.0000000", "2026-12-12T16:00:00.0000000", false)]
    [InlineData("declined", "2026-12-12T15:30:00.0000000", "2026-12-12T16:00:00.0000000", false)]
    [InlineData("none", "2026-12-12T15:30:00.0000000", "2026-12-12T16:00:00.0000000", false)]
    [InlineData("notResponded", "2026-12-12T16:30:00.0000000", "2026-12-12T17:00:00.0000000", false)]
    [InlineData("notResponded", "2026-12-12T15:30:00.0000000", "2026-12-12T16:30:00.0000000", false)]
    [InlineData("notResponded", "2026-12-12T15:30:00.0000000", "2026-12-12T16:00:00.0000000", true)]
    public async Task Respond_EventAnsweredMovedOrCancelledSinceRead_ReturnsChangedAndPostsNothing(
        string response, string start, string end, bool cancelled)
    {
        var (mailbox, handler, _) = CreateForAnswer(EventCheck(response, start, end, cancelled));

        var outcome = await mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None);

        Assert.Equal(ResponseOutcome.Changed, outcome);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Respond_TimedEventMadeAllDay_ReturnsChanged()
    {
        var (mailbox, handler, _) = CreateForAnswer(EventCheck(allDay: true));

        var outcome = await mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None);

        Assert.Equal(ResponseOutcome.Changed, outcome);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData("2026-12-12T00:00:00.0000000", "2026-12-14T00:00:00.0000000", ResponseOutcome.Sent)]
    [InlineData("2026-12-12T00:00:00.0000000", "2026-12-15T00:00:00.0000000", ResponseOutcome.Changed)]
    [InlineData("2026-12-13T00:00:00.0000000", "2026-12-14T00:00:00.0000000", ResponseOutcome.Changed)]
    public async Task Respond_AllDayEvent_ComparesDays(string start, string end, ResponseOutcome expected)
    {
        var (mailbox, _, _) = CreateForAnswer(EventCheck(start: start, end: end, allDay: true));

        var outcome = await mailbox.RespondAsync(AllDayOne, Decision.Decline, null, CancellationToken.None);

        Assert.Equal(expected, outcome);
    }

    private static readonly Instant YearAhead = From + Duration.FromDays(366);

    private static string SeriesMaster(string range, string response = "notResponded", bool cancelled = false) =>
        $$"""
            {
              "recurrence": {
                "pattern": { "type": "weekly", "interval": 1, "daysOfWeek": ["tuesday"] },
                "range": {{range}}
              },
              "start": { "dateTime": "2026-12-08T15:00:00.0000000", "timeZone": "UTC" },
              "end": { "dateTime": "2026-12-08T15:30:00.0000000", "timeZone": "UTC" },
              "changeKey": "ck-1",
              "responseStatus": { "response": "{{response}}" },
              "isCancelled": {{(cancelled ? "true" : "false")}}
            }
            """;

    private const string EndDateRange =
        """{ "type": "endDate", "startDate": "2026-12-08", "endDate": "2027-03-01", "recurrenceTimeZone": "Pacific Standard Time" }""";

    private static string InstancesPage(string? nextLink, params string[] instances)
    {
        var link = nextLink is null ? string.Empty : $"\"@odata.nextLink\": \"{nextLink}\",";
        return $"{{ {link} \"value\": [{string.Join(",", instances)}] }}";
    }

    private static MailboxUnderTest CreateForSeries(string master, Func<string, string> instances) =>
        Create((request, _) => FakeResponse.Ok(request.RequestUri!.AbsolutePath.EndsWith("/instances")
            ? instances(request.RequestUri.Query)
            : master));

    [Fact]
    public async Task ReadSeries_ReadsTheMasterThenItsInstancesInUtc()
    {
        var (mailbox, handler, _) = CreateForSeries(
            SeriesMaster(EndDateRange),
            _ => InstancesPage(null, SeriesOccurrence("a-1", "master-1", "notResponded"), SeriesOccurrence("a-2", "master-1", "notResponded")));

        var read = await mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None);

        Assert.Equal(
            ["/v1.0/me/events/master-1", "/v1.0/me/events/master-1/instances"],
            handler.Requests.Select(r => r.Url.AbsolutePath));
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Contains("outlook.timezone=\"UTC\"", string.Join(",", r.Headers["Prefer"]));
        });
        var masterQuery = Uri.UnescapeDataString(handler.Requests[0].Url.Query);
        Assert.Contains("$select=start,end,changeKey,responseStatus,isCancelled", masterQuery);
        var instancesQuery = Uri.UnescapeDataString(handler.Requests[1].Url.Query);
        Assert.Contains("startDateTime=2026-12-07T17:00:00", instancesQuery);
        Assert.Contains("endDateTime=2027-12-08T17:00:00", instancesQuery);
        Assert.Contains("$top=200", instancesQuery);
        Assert.Contains(
            "$select=id,createdDateTime,subject,organizer,start,end,isAllDay,isOrganizer,isCancelled,responseRequested,responseStatus,type,seriesMasterId",
            instancesQuery);
        Assert.Equal("ck-1", read.ChangeKey);
        Assert.True(read.MasterPending);
        Assert.True(read.AllInstancesPending);
        Assert.Equal(["a-1", "a-2"], read.Instances.Select(i => i.EventId));
        Assert.All(read.Instances, i => Assert.Equal("master-1", i.SeriesMasterId));
    }

    [Theory]
    [InlineData("""{ "type": "noEnd", "startDate": "2026-12-08", "recurrenceTimeZone": "Pacific Standard Time" }""")]
    [InlineData("""{ "type": "numbered", "startDate": "2026-12-08", "numberOfOccurrences": 10, "recurrenceTimeZone": "Pacific Standard Time" }""")]
    [InlineData("""{ "type": "endDate", "startDate": "2026-12-08", "endDate": "2027-03-01", "recurrenceTimeZone": "Pacific Standard Time" }""")]
    [InlineData("""{ "type": "endDate", "startDate": "2026-12-08", "endDate": "2028-01-04", "recurrenceTimeZone": "Pacific Standard Time" }""")]
    [InlineData("""{ "type": "endDate", "startDate": "2026-12-08", "recurrenceTimeZone": "Pacific Standard Time" }""")]
    public async Task ReadSeries_AnyRecurrenceEnd_ReadsInstancesForTheWholeRange(string range)
    {
        var (mailbox, handler, _) = CreateForSeries(
            SeriesMaster(range),
            _ => InstancesPage(null, SeriesOccurrence("a-1", "master-1", "notResponded")));

        await mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None);

        Assert.Contains("endDateTime=2027-12-08T17:00:00", Uri.UnescapeDataString(handler.Requests[1].Url.Query));
    }

    [Fact]
    public async Task ReadSeries_FollowsNextLinks()
    {
        var (mailbox, handler, _) = CreateForSeries(
            SeriesMaster(EndDateRange),
            query => query.Contains("skiptoken")
                ? InstancesPage(null, SeriesOccurrence("a-2", "master-1", "notResponded"))
                : InstancesPage(
                    "https://graph.microsoft.com/v1.0/me/events/master-1/instances?$skiptoken=p2",
                    SeriesOccurrence("a-1", "master-1", "notResponded")));

        var read = await mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Contains("outlook.timezone=\"UTC\"", string.Join(",", handler.Requests[2].Headers["Prefer"]));
        Assert.Equal(["a-1", "a-2"], read.Instances.Select(i => i.EventId));
        Assert.True(read.AllInstancesPending);
    }

    [Fact]
    public async Task ReadSeries_RepeatedNextLink_Throws()
    {
        var (mailbox, _, _) = CreateForSeries(
            SeriesMaster(EndDateRange),
            _ => InstancesPage(
                "https://graph.microsoft.com/v1.0/me/events/master-1/instances?$skiptoken=same",
                SeriesOccurrence("a-1", "master-1", "notResponded")));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None));
    }

    [Fact]
    public async Task ReadSeries_NextLinkOutsideGraph_ThrowsWithoutFollowingIt()
    {
        var (mailbox, handler, _) = CreateForSeries(
            SeriesMaster(EndDateRange),
            _ => InstancesPage(
                "https://example.com/v1.0/me/events/master-1/instances?$skiptoken=p2",
                SeriesOccurrence("a-1", "master-1", "notResponded")));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("accepted", false, "2026-12-08T15:00:00.0000000")]
    [InlineData("tentativelyAccepted", false, "2026-12-08T15:00:00.0000000")]
    [InlineData("notResponded", true, "2026-12-08T15:00:00.0000000")]
    [InlineData("notResponded", false, "not a date")]
    public async Task ReadSeries_AnInstanceAnsweredCancelledOrUnreadable_IsReported(string response, bool cancelled, string start)
    {
        var (mailbox, _, _) = CreateForSeries(
            SeriesMaster(EndDateRange),
            _ => InstancesPage(
                null,
                SeriesOccurrence("a-1", "master-1", "notResponded"),
                SeriesOccurrence("a-2", "master-1", response, cancelled, start)));

        var read = await mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None);

        Assert.False(read.AllInstancesPending);
        Assert.Equal(["a-1"], read.Instances.Select(i => i.EventId));
    }

    [Theory]
    [InlineData("accepted", false)]
    [InlineData("declined", false)]
    [InlineData("notResponded", true)]
    public async Task ReadSeries_MasterAnsweredOrCancelled_IsReported(string response, bool cancelled)
    {
        var (mailbox, _, _) = CreateForSeries(
            SeriesMaster(EndDateRange, response, cancelled),
            _ => InstancesPage(null, SeriesOccurrence("a-1", "master-1", "notResponded")));

        var read = await mailbox.ReadSeriesAsync("master-1", From, YearAhead, CancellationToken.None);

        Assert.False(read.MasterPending);
    }

    [Fact]
    public async Task RespondToSeries_Unanswered_ChecksTheMasterThenPostsToIt()
    {
        var (mailbox, handler, _) = CreateForAnswer(MasterCheck());

        var outcome = await mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.Decline, "Outside my hours.", CancellationToken.None);

        Assert.Equal(ResponseOutcome.Sent, outcome);
        Assert.Equal(
            ["/v1.0/me/events/master-1", "/v1.0/me/events/master-1/decline"],
            handler.Requests.Select(r => r.Url.AbsolutePath));
        var query = Uri.UnescapeDataString(handler.Requests[0].Url.Query);
        Assert.Contains("$select=responseStatus,isCancelled,changeKey", query);
        using var json = JsonDocument.Parse(handler.Requests[1].Body!);
        var body = BodyProperties(json);
        Assert.Equal("Outside my hours.", body["comment"].GetString());
        Assert.True(body["sendresponse"].GetBoolean());
    }

    private static string MasterCheck(string response = "notResponded", bool cancelled = false, string changeKey = "ck-1") =>
        $$"""
            {
              "responseStatus": { "response": "{{response}}" },
              "isCancelled": {{(cancelled ? "true" : "false")}},
              "changeKey": "{{changeKey}}"
            }
            """;

    [Theory]
    [InlineData("accepted", false, "ck-1")]
    [InlineData("declined", false, "ck-1")]
    [InlineData("notResponded", true, "ck-1")]
    [InlineData("notResponded", false, "ck-2")]
    [InlineData("notResponded", false, "")]
    public async Task RespondToSeries_MasterAnsweredCancelledOrChanged_ReturnsChangedAndPostsNothing(
        string response, bool cancelled, string changeKey)
    {
        var (mailbox, handler, _) = CreateForAnswer(MasterCheck(response, cancelled, changeKey));

        var outcome = await mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.Tentative, null, CancellationToken.None);

        Assert.Equal(ResponseOutcome.Changed, outcome);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Respond_DecisionNone_SendsNothing()
    {
        var (mailbox, handler, _) = Create();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            mailbox.RespondAsync(EventOne, Decision.None, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.None, null, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Respond_GraphError_Throws()
    {
        var (mailbox, _, _) = Create((_, _) => new FakeResponse(
            HttpStatusCode.Forbidden,
            """{ "error": { "code": "ErrorAccessDenied", "message": "Access is denied." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None));
        Assert.Equal(403, ex.ResponseStatusCode);
    }

    [Theory]
    [InlineData("ErrorItemNotFound")]
    [InlineData("errorItemNotFound")]
    public async Task Respond_EventNotFoundWhenChecked_ReturnsGone(string code)
    {
        var (mailbox, handler, _) = Create((_, _) => new FakeResponse(
            HttpStatusCode.NotFound,
            $$"""{ "error": { "code": "{{code}}", "message": "Not found." } }"""));

        var outcome = await mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None);
        var series = await mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.Decline, null, CancellationToken.None);

        Assert.Equal(ResponseOutcome.Gone, outcome);
        Assert.Equal(ResponseOutcome.Gone, series);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Respond_AnswerNotFound_ReturnsGone()
    {
        var (mailbox, _, _) = CreateForAnswer(EventCheck(), HttpStatusCode.NotFound);

        var outcome = await mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None);

        Assert.Equal(ResponseOutcome.Gone, outcome);
    }

    [Theory]
    [InlineData("ResourceNotFound")]
    [InlineData("UnknownError")]
    public async Task Respond_OtherNotFoundWhenChecked_Throws(string code)
    {
        var (mailbox, handler, _) = Create((_, _) => new FakeResponse(
            HttpStatusCode.NotFound,
            $$"""{ "error": { "code": "{{code}}", "message": "Not found." } }"""));

        var single = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None));
        var series = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.Decline, null, CancellationToken.None));

        Assert.Equal(404, single.ResponseStatusCode);
        Assert.Equal(404, series.ResponseStatusCode);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task Respond_ItemNotFoundCodeWithAnotherStatusWhenChecked_Throws(HttpStatusCode status)
    {
        var (mailbox, handler, _) = Create((_, _) => new FakeResponse(
            status,
            """{ "error": { "code": "ErrorItemNotFound", "message": "Not found." } }"""));

        var single = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None));
        var series = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondToSeriesAsync("master-1", "ck-1", Decision.Decline, null, CancellationToken.None));

        Assert.Equal((int)status, single.ResponseStatusCode);
        Assert.Equal((int)status, series.ResponseStatusCode);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
    }

    [Fact]
    public async Task Respond_AnswerItemNotFoundCodeWithAnotherStatus_Throws()
    {
        var (mailbox, _, _) = Create((request, _) => request.Method == HttpMethod.Get
            ? FakeResponse.Ok(EventCheck())
            : new FakeResponse(HttpStatusCode.BadRequest, """{ "error": { "code": "ErrorItemNotFound", "message": "Not found." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None));
        Assert.Equal(400, ex.ResponseStatusCode);
    }

    [Fact]
    public async Task Respond_AnswerOtherNotFound_Throws()
    {
        var (mailbox, _, _) = Create((request, _) => request.Method == HttpMethod.Get
            ? FakeResponse.Ok(EventCheck())
            : new FakeResponse(HttpStatusCode.NotFound, """{ "error": { "code": "ResourceNotFound", "message": "Not found." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() =>
            mailbox.RespondAsync(EventOne, Decision.Decline, null, CancellationToken.None));
        Assert.Equal(404, ex.ResponseStatusCode);
    }
}
