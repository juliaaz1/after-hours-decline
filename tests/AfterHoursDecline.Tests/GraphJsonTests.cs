using System.Text.Json;
using AfterHoursDecline.Graph;

namespace AfterHoursDecline.Tests;

public sealed class GraphJsonTests
{
    private static Event ReadEvent(string json) => JsonSerializer.Deserialize(json, GraphJsonContext.Default.Event)!;

    [Theory]
    [InlineData("notResponded", ResponseType.NotResponded)]
    [InlineData("NOTRESPONDED", ResponseType.NotResponded)]
    [InlineData("tentativelyAccepted", ResponseType.TentativelyAccepted)]
    [InlineData("5", ResponseType.NotResponded)]
    public void Enum_ReadsNamesInAnyCaseAndNumbers(string value, ResponseType expected)
    {
        var e = ReadEvent($$"""{ "responseStatus": { "response": "{{value}}" } }""");

        Assert.Equal(expected, e.ResponseStatus?.Response);
    }

    [Fact]
    public void Enum_UnknownValue_IsNullAndTheRestIsRead()
    {
        var e = ReadEvent("""{ "id": "evt-1", "type": "unknownFutureValue", "responseStatus": { "response": 3 } }""");

        Assert.Equal("evt-1", e.Id);
        Assert.Null(e.Type);
        Assert.Null(e.ResponseStatus?.Response);
    }

    [Fact]
    public void Fields_OfTheWrongKind_AreNullAndTheRestIsRead()
    {
        var e = ReadEvent("""
            {
              "id": "evt-1",
              "subject": 5,
              "isAllDay": "yes",
              "isOrganizer": { "value": true },
              "createdDateTime": "not a date",
              "seriesMasterId": ["m"],
              "start": { "dateTime": 7, "timeZone": "UTC" },
              "isCancelled": false
            }
            """);

        Assert.Equal("evt-1", e.Id);
        Assert.Null(e.Subject);
        Assert.Null(e.IsAllDay);
        Assert.Null(e.IsOrganizer);
        Assert.Null(e.CreatedDateTime);
        Assert.Null(e.SeriesMasterId);
        Assert.Null(e.Start?.DateTime);
        Assert.Equal("UTC", e.Start?.TimeZone);
        Assert.False(e.IsCancelled);
    }

    [Theory]
    [InlineData("2026-12-05T10:00:00Z", "2026-12-05T10:00:00+00:00")]
    [InlineData("2026-12-05T10:00:00.1234567Z", "2026-12-05T10:00:00.1234567+00:00")]
    [InlineData("2026-12-05T10:00:00+02:00", "2026-12-05T10:00:00+02:00")]
    public void CreatedDateTime_ReadsIsoValues(string value, string expected)
    {
        var e = ReadEvent($$"""{ "createdDateTime": "{{value}}" }""");

        Assert.Equal(DateTimeOffset.Parse(expected), e.CreatedDateTime);
    }

    [Fact]
    public void PropertyNames_AreCaseSensitive()
    {
        var e = ReadEvent("""{ "Id": "evt-1", "IsAllDay": true }""");

        Assert.Null(e.Id);
        Assert.Null(e.IsAllDay);
    }

    [Fact]
    public void Page_ReadsNextLinkAndSkipsUnknownFields()
    {
        var page = JsonSerializer.Deserialize(
            """
            {
              "@odata.context": "https://graph.microsoft.com/v1.0/$metadata#Collection(event)",
              "@odata.nextLink": "https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2",
              "value": [ { "id": "evt-1", "body": { "contentType": "html", "content": "<p>x</p>" }, "attendees": [] } ]
            }
            """,
            GraphJsonContext.Default.EventCollectionResponse)!;

        Assert.Equal("https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2", page.OdataNextLink);
        Assert.Equal("evt-1", Assert.Single(page.Value!).Id);
    }

    [Fact]
    public void WorkingHours_UnknownOrMissingDays_AreNull()
    {
        var hours = JsonSerializer.Deserialize(
            """{ "daysOfWeek": ["monday", "funday", null, "FRIDAY"] }""",
            GraphJsonContext.Default.MailboxWorkingHours)!;

        Assert.Equal([GraphDayOfWeek.Monday, null, null, GraphDayOfWeek.Friday], hours.DaysOfWeek);
    }

    [Fact]
    public void AnswerBody_EscapesTheCommentLikeTheDefaultEncoder()
    {
        var json = JsonSerializer.Serialize(
            new AnswerBody { Comment = "Out \"x\" é <b>", SendResponse = true }, GraphJsonContext.Default.AnswerBody);

        Assert.Equal("""{"Comment":"Out \u0022x\u0022 \u00E9 \u003Cb\u003E","SendResponse":true}""", json);
    }
}
