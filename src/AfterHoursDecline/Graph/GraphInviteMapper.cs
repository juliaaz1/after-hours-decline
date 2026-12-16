using AfterHoursDecline.Deciding;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Graph;

public static class GraphInviteMapper
{
    public static bool IsPendingInvite(Event e) =>
        IsReadable(e)
        && e.IsOrganizer == false
        && e.IsCancelled != true
        && e.Type != EventType.SeriesMaster
        && e.ResponseRequested != false
        && !string.IsNullOrWhiteSpace(e.Organizer?.EmailAddress?.Address)
        && e.ResponseStatus?.Response == ResponseType.NotResponded;

    private static bool IsReadable(Event e) =>
        !e.Unreadable
        && e.Organizer?.Unreadable != true
        && e.Organizer?.EmailAddress?.Unreadable != true
        && e.Start?.Unreadable != true
        && e.End?.Unreadable != true
        && e.ResponseStatus?.Unreadable != true;

    public static bool IsStillUnanswered(Event e) =>
        e.IsCancelled != true && e.ResponseStatus?.Response == ResponseType.NotResponded;

    public static bool IsUnchanged(Event e, Invite invite)
    {
        if (!IsReadable(e) || !IsStillUnanswered(e) || (e.IsAllDay == true) != invite.IsAllDay)
        {
            return false;
        }
        if (invite.IsAllDay)
        {
            return ParseLocal(e.Start)?.Date == invite.AllDayStart && ParseLocal(e.End)?.Date == invite.AllDayEnd;
        }
        return ParseUtc(e.Start) == invite.Start && ParseUtc(e.End) == invite.End;
    }

    public static Invite? Map(Event e)
    {
        if (!IsReadable(e) || string.IsNullOrEmpty(e.Id) || e.CreatedDateTime is not { } created)
        {
            return null;
        }
        var subject = e.Subject ?? string.Empty;
        var organizer = e.Organizer?.EmailAddress?.Address ?? string.Empty;
        var createdInstant = Instant.FromDateTimeOffset(created);
        var seriesMasterId = string.IsNullOrEmpty(e.SeriesMasterId) ? null : e.SeriesMasterId;
        var type = ToInviteType(e.Type);

        if (e.IsAllDay == true)
        {
            var firstDay = ParseLocal(e.Start)?.Date;
            var endDay = ParseLocal(e.End)?.Date;
            if (firstDay is null || endDay is null)
            {
                return null;
            }
            return new Invite(
                e.Id,
                firstDay.Value.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
                endDay.Value.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
                true,
                firstDay,
                endDay,
                subject,
                organizer,
                createdInstant,
                seriesMasterId,
                type);
        }

        var start = ParseUtc(e.Start);
        var end = ParseUtc(e.End);
        if (start is null || end is null)
        {
            return null;
        }
        return new Invite(
            e.Id, start.Value, end.Value, false, null, null, subject, organizer, createdInstant, seriesMasterId, type);
    }

    private static InviteType ToInviteType(EventType? type) => type switch
    {
        EventType.Occurrence => InviteType.Occurrence,
        EventType.Exception => InviteType.Exception,
        EventType.SeriesMaster => InviteType.SeriesMaster,
        _ => InviteType.SingleInstance
    };

    private static LocalDateTime? ParseLocal(DateTimeTimeZone? value)
    {
        if (value?.DateTime is null)
        {
            return null;
        }
        var result = LocalDateTimePattern.ExtendedIso.Parse(value.DateTime);
        return result.Success ? result.Value : null;
    }

    private static Instant? ParseUtc(DateTimeTimeZone? value)
    {
        if (!string.Equals(value?.TimeZone, Constants.GraphUtcTimeZone, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return ParseLocal(value)?.InUtc().ToInstant();
    }
}
