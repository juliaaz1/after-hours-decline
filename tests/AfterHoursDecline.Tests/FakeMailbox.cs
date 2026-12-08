using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed record SentResponse(string EventId, Decision Decision, string? Message);

public sealed record ReadRange(Instant From, Instant To);

public sealed record SeriesReadCall(string SeriesMasterId, Instant From, Instant To);

public sealed class FakeMailbox(WorkingHours hours) : IMailbox
{
    public List<Invite> Invites { get; } = [];

    public List<SentResponse> Responses { get; } = [];

    public HashSet<string> SeriesNotAllPending { get; } = [];

    public List<ReadRange> Reads { get; } = [];

    public List<string> SeriesAnswered { get; } = [];

    public List<string> SeriesChangeKeys { get; } = [];

    public string? ChangeKey { get; set; } = "ck-1";

    public Dictionary<string, Func<Instant, Instant, SeriesRead>> Series { get; } = [];

    public List<SeriesReadCall> SeriesReads { get; } = [];

    public Exception? SeriesError { get; set; }

    public int HoursReads { get; private set; }

    public Instant? ServerTime { get; set; }

    public Exception? HoursError { get; set; }

    public Exception? InvitesError { get; set; }

    public Func<string, Exception?> RespondError { get; set; } = _ => null;

    public Func<string, ResponseOutcome> RespondOutcome { get; set; } = _ => ResponseOutcome.Sent;

    public Action<string> AfterRespond { get; set; } = _ => { };

    public string AccountId { get; set; } = "uid1.utid";

    public Task<string> ReadAccountIdAsync(CancellationToken ct) => Task.FromResult(AccountId);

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

    public Task<SeriesRead> ReadSeriesAsync(string seriesMasterId, Instant from, Instant to, CancellationToken ct)
    {
        SeriesReads.Add(new SeriesReadCall(seriesMasterId, from, to));
        if (SeriesError is not null)
        {
            throw SeriesError;
        }
        if (Series.TryGetValue(seriesMasterId, out var read))
        {
            return Task.FromResult(read(from, to));
        }
        var instances = Invites.Where(i => i.SeriesMasterId == seriesMasterId).ToList();
        var end = instances.Max(i => i.End);
        return Task.FromResult(
            new SeriesRead(ChangeKey, true, end, end < to ? end : to, instances, !SeriesNotAllPending.Contains(seriesMasterId)));
    }

    public Task<ResponseOutcome> RespondAsync(Invite invite, Decision decision, string? message, CancellationToken ct) =>
        Answer(invite.EventId, decision, message);

    public Task<ResponseOutcome> RespondToSeriesAsync(
        string seriesMasterId, string changeKey, Decision decision, string? message, CancellationToken ct)
    {
        SeriesAnswered.Add(seriesMasterId);
        SeriesChangeKeys.Add(changeKey);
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
