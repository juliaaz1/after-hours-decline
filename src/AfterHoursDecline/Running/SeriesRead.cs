using AfterHoursDecline.Deciding;

namespace AfterHoursDecline.Running;

public sealed record SeriesRead(
    string? ChangeKey,
    bool MasterPending,
    IReadOnlyList<Invite> Instances,
    bool AllInstancesPending);
