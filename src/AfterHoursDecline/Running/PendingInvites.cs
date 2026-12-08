using AfterHoursDecline.Deciding;

namespace AfterHoursDecline.Running;

public sealed record PendingInvites(IReadOnlyList<Invite> Invites, IReadOnlySet<string> SeriesNotAllPending);
