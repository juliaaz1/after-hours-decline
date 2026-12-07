using NodaTime;

namespace AfterHoursDecline.Deciding;

public sealed record Invite(
    string EventId,
    Instant Start,
    Instant End,
    bool IsAllDay,
    LocalDate? AllDayStart,
    LocalDate? AllDayEnd,
    string Subject,
    string OrganizerAddress,
    Instant Created);
