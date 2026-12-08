using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed record SentResponse(string EventId, Decision Decision, string? Message);

public sealed record ReadRange(Instant From, Instant To);

public sealed class FakeMailbox(WorkingHours hours) : IMailbox
{
    public List<Invite> Invites { get; } = [];

    public List<SentResponse> Responses { get; } = [];

    public HashSet<string> SeriesNotAllPending { get; } = [];

    public List<ReadRange> Reads { get; } = [];

    public List<string> SeriesAnswered { get; } = [];

    public int HoursReads { get; private set; }

    public Instant? ServerTime { get; set; }

    public Exception? HoursError { get; set; }

    public Exception? InvitesError { get; set; }

    public Func<string, Exception?> RespondError { get; set; } = _ => null;

    public Func<string, ResponseOutcome> RespondOutcome { get; set; } = _ => ResponseOutcome.Sent;

    public Action<string> AfterRespond { get; set; } = _ => { };

    public Task<PendingInvites> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct)
    {
        Reads.Add(new ReadRange(from, to));
        if (InvitesError is not null)
        {
            throw InvitesError;
        }
        return Task.FromResult(new PendingInvites(Invites.ToList(), SeriesNotAllPending.ToHashSet()));
    }

    public Task<MailboxHours> ReadWorkingHoursAsync(CancellationToken ct)
    {
        HoursReads++;
        if (HoursError is not null)
        {
            throw HoursError;
        }
        return Task.FromResult(new MailboxHours(hours, ServerTime));
    }

    public Task<ResponseOutcome> RespondAsync(Invite invite, Decision decision, string? message, CancellationToken ct) =>
        Answer(invite.EventId, decision, message);

    public Task<ResponseOutcome> RespondToSeriesAsync(
        string seriesMasterId, Decision decision, string? message, CancellationToken ct)
    {
        SeriesAnswered.Add(seriesMasterId);
        return Answer(seriesMasterId, decision, message);
    }

    private Task<ResponseOutcome> Answer(string eventId, Decision decision, string? message)
    {
        var error = RespondError(eventId);
        if (error is not null)
        {
            throw error;
        }
        var outcome = RespondOutcome(eventId);
        if (outcome == ResponseOutcome.Sent)
        {
            Responses.Add(new SentResponse(eventId, decision, message));
        }
        AfterRespond(eventId);
        return Task.FromResult(outcome);
    }
}
