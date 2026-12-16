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

public enum DecisionReason
{
    Allowed,
    Inside,
    BeforeHours,
    AfterHours,
    NotWorkingDay,
    OutsideHours,
    PartlyOutside,
    NoTime,
    Unavailable
}

public sealed record DecisionExplanation(Decision Decision, DecisionReason Reason);

public sealed class InviteDecider(DeclineSettings settings)
{
    public Decision Decide(Invite invite, WorkingHours hours) => Explain(invite, hours).Decision;

    public DecisionExplanation Explain(Invite invite, WorkingHours hours)
    {
        var available = hours with { Unavailable = settings.Unavailable };
        if (IsAllowed(invite))
        {
            return new(Decision.None, DecisionReason.Allowed);
        }
        if (invite.IsAllDay)
        {
            return ExplainAllDay(invite, available);
        }
        if (invite.End < invite.Start)
        {
            return new(Decision.None, DecisionReason.NoTime);
        }
        if (invite.End == invite.Start)
        {
            return available.Contains(invite.Start) ? Inside() : Outside(invite, hours);
        }

        var inside = available.InsideDuration(invite.Start, invite.End);
        if (inside == Duration.Zero)
        {
            return Outside(invite, hours);
        }
        if (inside == invite.End - invite.Start)
        {
            return Inside();
        }
        var partly = settings.PartlyOutside switch
        {
            PartlyOutsidePolicy.Decline => Decision.Decline,
            PartlyOutsidePolicy.Tentative => Decision.Tentative,
            _ => Decision.None
        };
        return new(partly, DecisionReason.PartlyOutside);
    }

    private static DecisionExplanation Inside() => new(Decision.None, DecisionReason.Inside);

    private DecisionExplanation ExplainAllDay(Invite invite, WorkingHours hours)
    {
        if (invite.AllDayStart is not { } first)
        {
            return Inside();
        }
        var endExclusive = invite.AllDayEnd is { } end && end > first ? end : first.PlusDays(1);
        for (var day = first; day < endExclusive; day = day.PlusDays(1))
        {
            if (hours.IsWorkingDay(day))
            {
                return Inside();
            }
        }
        return new(OutsideDecision(), DecisionReason.NotWorkingDay);
    }

    private DecisionExplanation Outside(Invite invite, WorkingHours hours)
    {
        var plain = hours with { Unavailable = [] };
        return new(OutsideDecision(), IsInsideIgnoringBlocks(invite, plain) ? DecisionReason.Unavailable : OutsideReason(invite, plain));
    }

    private static bool IsInsideIgnoringBlocks(Invite invite, WorkingHours hours) =>
        invite.End == invite.Start
            ? hours.Contains(invite.Start)
            : hours.InsideDuration(invite.Start, invite.End) > Duration.Zero;

    private static DecisionReason OutsideReason(Invite invite, WorkingHours hours)
    {
        var start = invite.Start.InZone(hours.Zone).LocalDateTime;
        var end = invite.End.InZone(hours.Zone).LocalDateTime;
        var lastDay = end.Date;
        if (end > start && end.TimeOfDay == LocalTime.Midnight)
        {
            lastDay = lastDay.PlusDays(-1);
        }
        var touchesWorkingDay = false;
        for (var day = start.Date; day <= lastDay; day = day.PlusDays(1))
        {
            touchesWorkingDay |= hours.IsWorkingDay(day);
        }
        if (!touchesWorkingDay)
        {
            return DecisionReason.NotWorkingDay;
        }
        if (start.Date != end.Date || hours.End <= hours.Start)
        {
            return DecisionReason.OutsideHours;
        }
        if (end.TimeOfDay <= hours.Start)
        {
            return DecisionReason.BeforeHours;
        }
        return start.TimeOfDay >= hours.End ? DecisionReason.AfterHours : DecisionReason.OutsideHours;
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
