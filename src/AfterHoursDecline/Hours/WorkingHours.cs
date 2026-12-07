using NodaTime;

namespace AfterHoursDecline.Hours;

public sealed record WorkingHours(IReadOnlySet<IsoDayOfWeek> Days, LocalTime Start, LocalTime End, DateTimeZone Zone)
{
    public bool IsWorkingDay(LocalDate date) => Days.Contains(date.DayOfWeek);

    public bool Contains(Instant instant)
    {
        var date = instant.InZone(Zone).Date;
        for (var day = date.PlusDays(-1); day <= date; day = day.PlusDays(1))
        {
            if (IsWorkingDay(day) && WindowStart(day) <= instant && instant < WindowEnd(day))
            {
                return true;
            }
        }
        return false;
    }

    public Duration InsideDuration(Instant start, Instant end)
    {
        var inside = Duration.Zero;
        if (end <= start)
        {
            return inside;
        }
        var lastDay = end.InZone(Zone).Date;
        for (var day = start.InZone(Zone).Date.PlusDays(-1); day <= lastDay; day = day.PlusDays(1))
        {
            if (!IsWorkingDay(day))
            {
                continue;
            }
            var from = Instant.Max(start, WindowStart(day));
            var to = Instant.Min(end, WindowEnd(day));
            if (to > from)
            {
                inside += to - from;
            }
        }
        return inside;
    }

    private Instant WindowStart(LocalDate day) => (day + Start).InZoneLeniently(Zone).ToInstant();

    private Instant WindowEnd(LocalDate day)
    {
        var endDay = End > Start ? day : day.PlusDays(1);
        return (endDay + End).InZoneLeniently(Zone).ToInstant();
    }
}
