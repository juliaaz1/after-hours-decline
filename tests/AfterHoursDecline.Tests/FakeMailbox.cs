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

    public List<ReadRange> Reads { get; } = [];

    public int HoursReads { get; private set; }

    public Exception? HoursError { get; set; }

    public Exception? InvitesError { get; set; }

    public Func<string, Exception?> RespondError { get; set; } = _ => null;

    public Action<string> AfterRespond { get; set; } = _ => { };

    public Task<IReadOnlyList<Invite>> ReadPendingInvitesAsync(Instant from, Instant to, CancellationToken ct)
    {
        Reads.Add(new ReadRange(from, to));
        if (InvitesError is not null)
        {
            throw InvitesError;
        }
        return Task.FromResult<IReadOnlyList<Invite>>(Invites.ToList());
    }

    public Task<WorkingHours> ReadWorkingHoursAsync(CancellationToken ct)
    {
        HoursReads++;
        if (HoursError is not null)
        {
            throw HoursError;
        }
        return Task.FromResult(hours);
    }

    public Task RespondAsync(string eventId, Decision decision, string? message, CancellationToken ct)
    {
        var error = RespondError(eventId);
        if (error is not null)
        {
            throw error;
        }
        Responses.Add(new SentResponse(eventId, decision, message));
        AfterRespond(eventId);
        return Task.CompletedTask;
    }
}
