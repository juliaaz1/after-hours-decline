using System.Text.Json.Serialization;

namespace AfterHoursDecline.Graph;

public enum EventType
{
    SingleInstance,
    Occurrence,
    Exception,
    SeriesMaster
}

public enum ResponseType
{
    None,
    Organizer,
    TentativelyAccepted,
    Accepted,
    Declined,
    NotResponded
}

public enum GraphDayOfWeek
{
    Sunday,
    Monday,
    Tuesday,
    Wednesday,
    Thursday,
    Friday,
    Saturday
}

public sealed class Event
{
    public string? Id { get; set; }
    public DateTimeOffset? CreatedDateTime { get; set; }
    public string? Subject { get; set; }
    public Recipient? Organizer { get; set; }
    public DateTimeTimeZone? Start { get; set; }
    public DateTimeTimeZone? End { get; set; }
    public bool? IsAllDay { get; set; }
    public bool? IsOrganizer { get; set; }
    public bool? IsCancelled { get; set; }
    public bool? ResponseRequested { get; set; }
    public ResponseStatus? ResponseStatus { get; set; }
    public EventType? Type { get; set; }
    public string? SeriesMasterId { get; set; }
    public string? ChangeKey { get; set; }
}

public sealed class DateTimeTimeZone
{
    public string? DateTime { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class Recipient
{
    public EmailAddress? EmailAddress { get; set; }
}

public sealed class EmailAddress
{
    public string? Address { get; set; }
}

public sealed class ResponseStatus
{
    public ResponseType? Response { get; set; }
}

public sealed class EventCollectionResponse
{
    [JsonPropertyName(Constants.GraphNextLinkField)]
    public string? OdataNextLink { get; set; }

    public List<Event>? Value { get; set; }
}

public sealed class MailboxWorkingHours
{
    public List<GraphDayOfWeek?>? DaysOfWeek { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public TimeZoneBase? TimeZone { get; set; }
}

public sealed class TimeZoneBase
{
    public string? Name { get; set; }
}

public sealed class AnswerBody
{
    [JsonPropertyName(Constants.GraphCommentField)]
    public string? Comment { get; set; }

    [JsonPropertyName(Constants.GraphSendResponseField)]
    public bool SendResponse { get; set; }
}

public sealed class ODataErrorBody
{
    public MainError? Error { get; set; }
}

public sealed class MainError
{
    public string? Code { get; set; }
    public string? Message { get; set; }
}
