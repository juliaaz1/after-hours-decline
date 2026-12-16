using NodaTime;

namespace AfterHoursDecline.Settings;

// A block of time on some days that counts as outside working hours. End is null when the block runs to the end of the day.
public sealed record UnavailableBlock(IReadOnlySet<IsoDayOfWeek> Days, LocalTime Start, LocalTime? End);
