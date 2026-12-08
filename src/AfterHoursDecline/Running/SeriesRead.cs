using AfterHoursDecline.Deciding;
using NodaTime;

namespace AfterHoursDecline.Running;

public sealed record SeriesRead(
    string? ChangeKey,
    bool MasterPending,
    Instant? SeriesEnd,
    Instant ReadTo,
    IReadOnlyList<Invite> Instances,
    bool AllInstancesPending);
