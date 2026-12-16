using System.Text.Json;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Graph;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class GraphInviteMapperTests
{
    private static readonly AfterHoursDecline.Hours.WorkingHours MondayToFriday = new(
        new HashSet<IsoDayOfWeek>
        {
            IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
        },
        new LocalTime(8, 0),
        new LocalTime(17, 0),
        DateTimeZoneProviders.Tzdb["America/Los_Angeles"]);

    private static Event Fixture(string id)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "graph-mapper-events.json"));
        var page = JsonSerializer.Deserialize(json, GraphJsonContext.Default.EventCollectionResponse)!;
        return page.Value!.Single(e => e.Id == id || (id.Length == 0 && e.Id is null));
    }

    private static Decision Decide(Invite invite) =>
        new InviteDecider(new DeclineSettings(60, 5, ResponseAction.Decline, PartlyOutsidePolicy.Ignore, null, false, 20, new AllowList([], [], [])))
            .Decide(invite, MondayToFriday);

    [Fact]
    public void Map_TimedEvent_ReadsUtcTimesAndFields()
    {
        var invite = GraphInviteMapper.Map(Fixture("timed-1"));

        Assert.NotNull(invite);
        Assert.Equal("timed-1", invite.EventId);
        Assert.Equal(Instant.FromUtc(2026, 12, 12, 15, 30), invite.Start);
        Assert.Equal(Instant.FromUtc(2026, 12, 12, 16, 0), invite.End);
        Assert.False(invite.IsAllDay);
        Assert.Null(invite.AllDayStart);
        Assert.Null(invite.AllDayEnd);
        Assert.Equal("Quarterly budget review", invite.Subject);
        Assert.Equal("pat@example.com", invite.OrganizerAddress);
        Assert.Equal(Instant.FromUtc(2026, 12, 5, 10, 0), invite.Created);
        Assert.Null(invite.SeriesMasterId);
        Assert.Equal(InviteType.SingleInstance, invite.Type);
    }

    [Theory]
    [InlineData("occurrence-1", InviteType.Occurrence)]
    [InlineData("exception-1", InviteType.Exception)]
    public void Map_SeriesMember_ReadsSeriesMasterIdAndType(string id, InviteType type)
    {
        var invite = GraphInviteMapper.Map(Fixture(id));

        Assert.NotNull(invite);
        Assert.Equal("master-1", invite.SeriesMasterId);
        Assert.Equal(type, invite.Type);
    }

    [Fact]
    public void Map_NoType_IsSingleInstance()
    {
        var e = Fixture("timed-1");
        e.Type = null;

        Assert.Equal(InviteType.SingleInstance, GraphInviteMapper.Map(e)!.Type);
    }

    [Fact]
    public void Map_AllDaySaturdayToMonday_TakesDatesAsGivenWithExclusiveEnd()
    {
        var invite = GraphInviteMapper.Map(Fixture("allday-sat-to-mon"));

        Assert.NotNull(invite);
        Assert.True(invite.IsAllDay);
        Assert.Equal(new LocalDate(2026, 12, 12), invite.AllDayStart);
        Assert.Equal(new LocalDate(2026, 12, 15), invite.AllDayEnd);
    }

    [Fact]
    public void Map_AllDaySaturdayToMonday_CoversMondaySoDecisionIsNone()
    {
        var invite = GraphInviteMapper.Map(Fixture("allday-sat-to-mon"))!;

        Assert.Equal(Decision.None, Decide(invite));
    }

    [Fact]
    public void Map_AllDaySaturdayToSunday_IsAllDaysOffSoDecisionIsDecline()
    {
        var invite = GraphInviteMapper.Map(Fixture("allday-sat-to-sun"))!;

        Assert.Equal(new LocalDate(2026, 12, 12), invite.AllDayStart);
        Assert.Equal(new LocalDate(2026, 12, 14), invite.AllDayEnd);
        Assert.Equal(Decision.Decline, Decide(invite));
    }

    [Fact]
    public void Map_NoSubjectAndNoOrganizer_GivesEmptyStrings()
    {
        var invite = GraphInviteMapper.Map(Fixture("no-subject-no-organizer"));

        Assert.NotNull(invite);
        Assert.Equal(string.Empty, invite.Subject);
        Assert.Equal(string.Empty, invite.OrganizerAddress);
    }

    [Fact]
    public void Map_NullSubjectAndOrganizerWithoutAddress_GivesEmptyStrings()
    {
        var invite = GraphInviteMapper.Map(Fixture("organizer-without-address"));

        Assert.NotNull(invite);
        Assert.Equal(string.Empty, invite.Subject);
        Assert.Equal(string.Empty, invite.OrganizerAddress);
    }

    [Theory]
    [InlineData("no-created")]
    [InlineData("bad-end")]
    [InlineData("not-utc")]
    [InlineData("")]
    public void Map_MalformedEvent_ReturnsNull(string id)
    {
        Assert.Null(GraphInviteMapper.Map(Fixture(id)));
    }

    [Fact]
    public void Map_NoCreatedDateTime_IsMalformed()
    {
        var e = Fixture("timed-1");
        e.CreatedDateTime = null;

        Assert.Null(GraphInviteMapper.Map(e));
    }

    [Theory]
    [InlineData("event")]
    [InlineData("organizer")]
    [InlineData("emailAddress")]
    [InlineData("start")]
    [InlineData("end")]
    [InlineData("responseStatus")]
    public void Map_PartReadFromTheWrongKind_IsMalformedAndNotPending(string part)
    {
        var e = Fixture("timed-1");
        switch (part)
        {
            case "event":
                e.Unreadable = true;
                break;
            case "organizer":
                e.Organizer = new Recipient { Unreadable = true };
                break;
            case "emailAddress":
                e.Organizer = new Recipient { EmailAddress = new EmailAddress { Unreadable = true } };
                break;
            case "start":
                e.Start = new DateTimeTimeZone { Unreadable = true };
                break;
            case "end":
                e.End = new DateTimeTimeZone { Unreadable = true };
                break;
            default:
                e.ResponseStatus = new ResponseStatus { Unreadable = true };
                break;
        }

        Assert.Null(GraphInviteMapper.Map(e));
        Assert.False(GraphInviteMapper.IsPendingInvite(e));
    }

    [Fact]
    public void IsPendingInvite_ResponseNotRequested_IsFalse()
    {
        var e = Fixture("timed-1");
        e.ResponseRequested = false;

        Assert.False(GraphInviteMapper.IsPendingInvite(e));
        e.ResponseRequested = true;
        Assert.True(GraphInviteMapper.IsPendingInvite(e));
    }

    [Fact]
    public void IsPendingInvite_NoOrganizerAddress_IsFalse()
    {
        Assert.False(GraphInviteMapper.IsPendingInvite(Fixture("no-subject-no-organizer")));
        Assert.False(GraphInviteMapper.IsPendingInvite(Fixture("organizer-without-address")));
        var blank = Fixture("timed-1");
        blank.Organizer!.EmailAddress!.Address = "  ";
        Assert.False(GraphInviteMapper.IsPendingInvite(blank));
    }

    [Fact]
    public void IsPendingInvite_UnansweredInviteFromSomeoneElse_IsTrue()
    {
        var e = Fixture("timed-1");

        Assert.True(GraphInviteMapper.IsPendingInvite(e));
        e.ResponseStatus = new ResponseStatus { Response = ResponseType.NotResponded };
        Assert.True(GraphInviteMapper.IsPendingInvite(e));
    }

    [Fact]
    public void IsPendingInvite_ResponseNone_IsFalse()
    {
        var e = Fixture("timed-1");
        e.ResponseStatus = new ResponseStatus { Response = ResponseType.None };

        Assert.False(GraphInviteMapper.IsPendingInvite(e));
    }

    [Theory]
    [InlineData(ResponseType.Accepted)]
    [InlineData(ResponseType.TentativelyAccepted)]
    [InlineData(ResponseType.Declined)]
    [InlineData(ResponseType.Organizer)]
    public void IsPendingInvite_Answered_IsFalse(ResponseType response)
    {
        var e = Fixture("timed-1");
        e.ResponseStatus = new ResponseStatus { Response = response };

        Assert.False(GraphInviteMapper.IsPendingInvite(e));
    }

    [Fact]
    public void IsPendingInvite_OrganizerCancelledSeriesMasterOrMissingFlags_IsFalse()
    {
        var organizer = Fixture("timed-1");
        organizer.IsOrganizer = true;
        var unknownOrganizer = Fixture("timed-1");
        unknownOrganizer.IsOrganizer = null;
        var cancelled = Fixture("timed-1");
        cancelled.IsCancelled = true;
        var master = Fixture("timed-1");
        master.Type = EventType.SeriesMaster;
        var noStatus = Fixture("timed-1");
        noStatus.ResponseStatus = null;

        Assert.False(GraphInviteMapper.IsPendingInvite(organizer));
        Assert.False(GraphInviteMapper.IsPendingInvite(unknownOrganizer));
        Assert.False(GraphInviteMapper.IsPendingInvite(cancelled));
        Assert.False(GraphInviteMapper.IsPendingInvite(master));
        Assert.False(GraphInviteMapper.IsPendingInvite(noStatus));
    }
}
