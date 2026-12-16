using NodaTime;

namespace AfterHoursDecline.Hours;

public sealed record WorkingHours(IReadOnlySet<IsoDayOfWeek> Days, LocalTime Start, LocalTime End, DateTimeZone Zone)
{
    public IReadOnlyList<UnavailableBlock> Unavailable { get; init; } = [];

    public bool IsWorkingDay(LocalDate date) => Days.Contains(date.DayOfWeek);

    public bool Contains(Instant instant)
    {
        var date = instant.InZone(Zone).Date;
        for (var day = date.PlusDays(-1); day <= date; day = day.PlusDays(1))
        {
            if (IsWorkingDay(day) && WindowStart(day) <= instant && instant < WindowEnd(day))
            {
                return !InsideAnyBlock(instant, date);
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
                inside += to - from - BlockedDuration(from, to);
            }
        }
        return inside;
    }

    private bool InsideAnyBlock(Instant instant, LocalDate date)
    {
        foreach (var block in BlockIntervals(date.PlusDays(-1), date))
        {
            if (block.Contains(instant))
            {
                return true;
            }
        }
        return false;
    }

    private Duration BlockedDuration(Instant from, Instant to)
    {
        var blocks = BlockIntervals(from.InZone(Zone).Date.PlusDays(-1), to.InZone(Zone).Date);
        blocks.Sort((a, b) => a.Start.CompareTo(b.Start));
        var blocked = Duration.Zero;
        var covered = from;
        foreach (var block in blocks)
        {
            var blockStart = Instant.Max(block.Start, covered);
            var blockEnd = Instant.Min(block.End, to);
            if (blockEnd > blockStart)
            {
                blocked += blockEnd - blockStart;
                covered = blockEnd;
            }
        }
        return blocked;
    }

    private List<Interval> BlockIntervals(LocalDate first, LocalDate last)
    {
        var intervals = new List<Interval>();
        for (var day = first; day <= last; day = day.PlusDays(1))
        {
            foreach (var block in Unavailable)
            {
                if (!block.Days.Contains(day.DayOfWeek))
                {
                    continue;
                }
                var blockStart = (day + block.Start).InZoneLeniently(Zone).ToInstant();
                var runsToEndOfDay = block.End is null || block.End == LocalTime.Midnight;
                var endDay = runsToEndOfDay ? day.PlusDays(1) : day;
                var blockEnd = (endDay + (block.End ?? LocalTime.Midnight)).InZoneLeniently(Zone).ToInstant();
                if (blockEnd > blockStart)
                {
                    intervals.Add(new Interval(blockStart, blockEnd));
                }
            }
        }
        return intervals;
    }

    private Instant WindowStart(LocalDate day) => (day + Start).InZoneLeniently(Zone).ToInstant();

    private Instant WindowEnd(LocalDate day)
    {
        var endDay = End > Start ? day : day.PlusDays(1);
        return (endDay + End).InZoneLeniently(Zone).ToInstant();
    }
}
