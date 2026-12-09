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

// Unreadable is true for an object that Graph sent as another JSON kind. Its fields are then all null.
public abstract class GraphObject
{
    [JsonIgnore]
    public bool Unreadable { get; set; }
}

public sealed class Event : GraphObject
{
    public string? Id { get; set; }
    public DateTimeOffset? CreatedDateTime { get; set; }
    public string? Subject { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<Recipient>))]
    public Recipient? Organizer { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<DateTimeTimeZone>))]
    public DateTimeTimeZone? Start { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<DateTimeTimeZone>))]
    public DateTimeTimeZone? End { get; set; }

    public bool? IsAllDay { get; set; }
    public bool? IsOrganizer { get; set; }
    public bool? IsCancelled { get; set; }
    public bool? ResponseRequested { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<ResponseStatus>))]
    public ResponseStatus? ResponseStatus { get; set; }

    public EventType? Type { get; set; }
    public string? SeriesMasterId { get; set; }
    public string? ChangeKey { get; set; }
}

public sealed class DateTimeTimeZone : GraphObject
{
    public string? DateTime { get; set; }
    public string? TimeZone { get; set; }
}

public sealed class Recipient : GraphObject
{
    [JsonConverter(typeof(LenientObjectConverter<EmailAddress>))]
    public EmailAddress? EmailAddress { get; set; }
}

public sealed class EmailAddress : GraphObject
{
    public string? Address { get; set; }
}

public sealed class ResponseStatus : GraphObject
{
    public ResponseType? Response { get; set; }
}

public sealed class EventCollectionResponse
{
    [JsonPropertyName(Constants.GraphNextLinkField)]
    [JsonConverter(typeof(NextLinkConverter))]
    public string? OdataNextLink { get; set; }

    [JsonConverter(typeof(LenientEventListConverter))]
    public List<Event>? Value { get; set; }
}

public sealed class MailboxWorkingHours
{
    [JsonConverter(typeof(LenientListConverter<GraphDayOfWeek?>))]
    public List<GraphDayOfWeek?>? DaysOfWeek { get; set; }

    public string? StartTime { get; set; }
    public string? EndTime { get; set; }

    [JsonConverter(typeof(LenientObjectConverter<TimeZoneBase>))]
    public TimeZoneBase? TimeZone { get; set; }
}

public sealed class TimeZoneBase : GraphObject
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
