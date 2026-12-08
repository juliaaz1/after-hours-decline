using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using NodaTime;

namespace AfterHoursDecline.Running;

public interface IMailbox
{
    Task<PendingInvites> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct);

    Task<WorkingHours> ReadWorkingHoursAsync(CancellationToken ct);

    Task<ResponseOutcome> RespondAsync(Invite invite, Decision decision, string? message, CancellationToken ct);

    Task<ResponseOutcome> RespondToSeriesAsync(string seriesMasterId, Decision decision, string? message, CancellationToken ct);
}
