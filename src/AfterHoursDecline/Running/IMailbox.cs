using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using NodaTime;

namespace AfterHoursDecline.Running;

public interface IMailbox
{
    Task<IReadOnlyList<Invite>> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct);

    Task<WorkingHours> ReadWorkingHoursAsync(CancellationToken ct);

    Task<ResponseOutcome> RespondAsync(string eventId, Decision decision, string? message, CancellationToken ct);
}
