using AfterHoursDecline.Hours;
using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Deciding;

public enum Decision
{
    None,
    Decline,
    Tentative
}

public sealed class InviteDecider(DeclineSettings settings)
{
    public Decision Decide(Invite invite, WorkingHours hours, Instant handleCreatedAfter)
    {
        if (invite.Created < handleCreatedAfter || IsAllowed(invite))
        {
            return Decision.None;
        }
        if (invite.IsAllDay)
        {
            return DecideAllDay(invite, hours);
        }
        if (invite.End < invite.Start)
        {
            return Decision.None;
        }
        if (invite.End == invite.Start)
        {
            return hours.Contains(invite.Start) ? Decision.None : OutsideDecision();
        }

        var inside = hours.InsideDuration(invite.Start, invite.End);
        if (inside == Duration.Zero)
        {
            return OutsideDecision();
        }
        if (inside == invite.End - invite.Start)
        {
            return Decision.None;
        }
        return settings.PartlyOutside switch
        {
            PartlyOutsidePolicy.Decline => Decision.Decline,
            PartlyOutsidePolicy.Tentative => Decision.Tentative,
            _ => Decision.None
        };
    }

    private Decision DecideAllDay(Invite invite, WorkingHours hours)
    {
        if (invite.AllDayStart is not { } first)
        {
            return Decision.None;
        }
        var endExclusive = invite.AllDayEnd is { } end && end > first ? end : first.PlusDays(1);
        for (var day = first; day < endExclusive; day = day.PlusDays(1))
        {
            if (hours.IsWorkingDay(day))
            {
                return Decision.None;
            }
        }
        return OutsideDecision();
    }

    private Decision OutsideDecision() =>
        settings.Action == ResponseAction.Tentative ? Decision.Tentative : Decision.Decline;

    private bool IsAllowed(Invite invite)
    {
        var allow = settings.Allow;
        var address = (invite.OrganizerAddress ?? string.Empty).Trim();
        var subject = invite.Subject ?? string.Empty;
        if (allow.Organizers.Any(o => string.Equals(o, address, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        var at = address.LastIndexOf(Constants.EmailSeparator);
        if (at >= 0)
        {
            var domain = address[(at + 1)..];
            if (allow.Domains.Any(d => string.Equals(d, domain, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return allow.TitleContains.Any(word => subject.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
