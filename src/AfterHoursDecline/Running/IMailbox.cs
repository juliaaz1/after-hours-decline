using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using NodaTime;

namespace AfterHoursDecline.Running;

public interface IMailbox
{
    Task<string> ReadAccountIdAsync(CancellationToken ct);

    Task<PendingInvites> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct);

    Task<MailboxHours> ReadWorkingHoursAsync(CancellationToken ct);

    Task<SeriesRead> ReadSeriesAsync(string seriesMasterId, Instant from, Instant to, CancellationToken ct);

    Task<ResponseOutcome> RespondAsync(Invite invite, Decision decision, string? message, CancellationToken ct);

    Task<ResponseOutcome> RespondToSeriesAsync(
        string seriesMasterId, string changeKey, Decision decision, string? message, CancellationToken ct);
}
