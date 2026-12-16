using NodaTime;

namespace AfterHoursDecline.Deciding;

public enum InviteType
{
    SingleInstance,
    Occurrence,
    Exception,
    SeriesMaster
}

public sealed record Invite(
    string EventId,
    Instant Start,
    Instant End,
    bool IsAllDay,
    LocalDate? AllDayStart,
    LocalDate? AllDayEnd,
    string Subject,
    string OrganizerAddress,
    Instant Created,
    string? SeriesMasterId = null,
    InviteType Type = InviteType.SingleInstance)
{
    public bool IsInSeries => Type is InviteType.Occurrence or InviteType.Exception && !string.IsNullOrEmpty(SeriesMasterId);
}
