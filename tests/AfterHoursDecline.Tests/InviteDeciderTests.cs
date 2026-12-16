using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class InviteDeciderTests
{
    private static readonly DateTimeZone Pacific = DateTimeZoneProviders.Tzdb["America/Los_Angeles"];
    private static readonly Instant FirstRun = Instant.FromUtc(2026, 12, 1, 0, 0);
    private static readonly Instant AfterFirstRun = FirstRun + Duration.FromDays(1);

    private static readonly WorkingHours Weekdays8To5 = new(
        new HashSet<IsoDayOfWeek>
        {
            IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
        },
        new LocalTime(8, 0),
        new LocalTime(17, 0),
        Pacific);

    private static readonly UnavailableBlock Lunch = new(
        new HashSet<IsoDayOfWeek>
        {
            IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
        },
        new LocalTime(12, 0),
        new LocalTime(13, 0));

    private static DeclineSettings Settings(
        ResponseAction action = ResponseAction.Decline,
        PartlyOutsidePolicy partlyOutside = PartlyOutsidePolicy.Ignore,
        AllowList? allow = null) =>
        new(60, 5, action, partlyOutside, null, false, 20, allow ?? new AllowList([], [], []));

    private static Instant At(int year, int month, int day, int hour, int minute = 0) =>
        new LocalDateTime(year, month, day, hour, minute).InZoneStrictly(Pacific).ToInstant();

    private static Instant At(int month, int day, int hour, int minute = 0) => At(2026, month, day, hour, minute);

    private static Invite Timed(
        Instant start,
        Instant end,
        string subject = "Planning",
        string organizer = "organizer@example.com",
        Instant? created = null,
        string eventId = "event-1") =>
        new(eventId, start, end, false, null, null, subject, organizer, created ?? AfterFirstRun);

    private static Invite AllDay(LocalDate first, LocalDate endExclusive) =>
        new(
            "event-1",
            first.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
            endExclusive.AtStartOfDayInZone(DateTimeZone.Utc).ToInstant(),
            true,
            first,
            endExclusive,
            "Offsite",
            "organizer@example.com",
            AfterFirstRun);

    private static Decision Decide(Invite invite, DeclineSettings? settings = null, WorkingHours? hours = null) =>
        new InviteDecider(settings ?? Settings()).Decide(invite, hours ?? Weekdays8To5);

    [Fact]
    public void FullyInABlock_GetsTheOutsideAnswer_WithReasonUnavailable()
    {
        var settings = Settings(action: ResponseAction.Tentative) with { Unavailable = [Lunch] };
        var e = new InviteDecider(settings).Explain(Timed(At(12, 14, 12, 0), At(12, 14, 12, 30)), Weekdays8To5);
        Assert.Equal(new DecisionExplanation(Decision.Tentative, DecisionReason.Unavailable), e);
    }

    [Fact]
    public void PartlyInABlock_FollowsPartlyOutside()
    {
        var settings = Settings(partlyOutside: PartlyOutsidePolicy.Decline) with { Unavailable = [Lunch] };
        var e = new InviteDecider(settings).Explain(Timed(At(12, 14, 11, 30), At(12, 14, 12, 30)), Weekdays8To5);
        Assert.Equal(new DecisionExplanation(Decision.Decline, DecisionReason.PartlyOutside), e);
    }

    [Fact]
    public void AfterHours_WithABlockThatDay_KeepsAfterHours()
    {
        var settings = Settings() with { Unavailable = [Lunch] };
        var e = new InviteDecider(settings).Explain(Timed(At(12, 14, 18, 0), At(12, 14, 19, 0)), Weekdays8To5);
        Assert.Equal(DecisionReason.AfterHours, e.Reason);
    }

    [Fact]
    public void ZeroLengthInvite_InABlock_IsUnavailable()
    {
        var settings = Settings() with { Unavailable = [Lunch] };
        Assert.Equal(DecisionReason.Unavailable, new InviteDecider(settings).Explain(Timed(At(12, 14, 12, 15), At(12, 14, 12, 15)), Weekdays8To5).Reason);
    }

    [Fact]
    public void AllowedOrganizer_InABlock_IsLeftAlone()
    {
        var settings = Settings(allow: new AllowList(["organizer@example.com"], [], [])) with { Unavailable = [Lunch] };
        Assert.Equal(Decision.None, new InviteDecider(settings).Decide(Timed(At(12, 14, 12, 0), At(12, 14, 12, 30)), Weekdays8To5));
    }

    [Fact]
    public void AllDay_OnAWorkingDayWithABlock_IsUnchanged()
    {
        var settings = Settings() with { Unavailable = [Lunch] };
        Assert.Equal(Decision.None, new InviteDecider(settings).Decide(AllDay(new LocalDate(2026, 12, 14), new LocalDate(2026, 12, 15)), Weekdays8To5));
    }

    [Fact]
    public void RecurringSeries_OnlyFridayOccurrencesOnADayOff_AreAnswered()
    {
        var mondayToThursday = Weekdays8To5 with
        {
            Days = new HashSet<IsoDayOfWeek>
            {
                IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday
            }
        };

        int[] weekdays = [7, 8, 9, 10, 11, 14, 15, 16, 17, 18];
        var decisions = weekdays
            .Select(day => Timed(At(12, day, 10), At(12, day, 10, 30), eventId: $"occurrence-{day}"))
            .ToDictionary(o => o.EventId, o => Decide(o, hours: mondayToThursday));

        var answered = decisions.Where(d => d.Value != Decision.None).Select(d => d.Key).ToList();
        Assert.Equal(["occurrence-11", "occurrence-18"], answered);
        Assert.All(answered, id => Assert.Equal(Decision.Decline, decisions[id]));
    }

    [Fact]
    public void MeetingFrom430To530_HoursEndAt5_IsPartlyOutsideAndIgnoredByDefault()
    {
        var invite = Timed(At(12, 7, 16, 30), At(12, 7, 17, 30));

        Assert.Equal(Decision.None, Decide(invite));
    }

    [Fact]
    public void WindowsZoneHours_AreUsedWithoutError()
    {
        var hours = Weekdays8To5 with { Zone = WindowsZoneMapper.Resolve("Pacific Standard Time") };

        Assert.Equal(Decision.None, Decide(Timed(At(12, 7, 9), At(12, 7, 10)), hours: hours));
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 7, 7), At(12, 7, 7, 30)), hours: hours));
    }

    [Fact]
    public void DaylightSavingChangeDay_8amMeetingStaysInside()
    {
        var everyDay = Weekdays8To5 with
        {
            Days = new HashSet<IsoDayOfWeek>(Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None))
        };

        Assert.Equal(Decision.None, Decide(Timed(At(3, 8, 8), At(3, 8, 9)), hours: everyDay));
        Assert.Equal(Decision.None, Decide(Timed(At(11, 1, 8), At(11, 1, 9)), hours: everyDay));
        Assert.Equal(Decision.None, Decide(Timed(At(3, 9, 8), At(3, 9, 9))));
        Assert.Equal(Decision.None, Decide(Timed(At(11, 2, 8), At(11, 2, 9))));
    }

    [Fact]
    public void CreationTime_DoesNotChangeTheDecision()
    {
        var oldSaturdayInvite = Timed(At(12, 12, 10), At(12, 12, 11), created: FirstRun - Duration.FromDays(300));

        Assert.Equal(Decision.Decline, Decide(oldSaturdayInvite));
    }

    [Fact]
    public void WeekdayInsideHours_IsNotAnswered()
    {
        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 10), At(12, 8, 11))));
    }

    [Fact]
    public void WeekendDayOff_IsDeclined()
    {
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 12, 10), At(12, 12, 11))));
    }

    [Fact]
    public void BeforeHoursStart_IsDeclined()
    {
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 8, 7), At(12, 8, 7, 30))));
    }

    [Fact]
    public void EndingExactlyWhenHoursStart_IsDeclined()
    {
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 8, 7), At(12, 8, 8))));
    }

    [Fact]
    public void AfterHoursEnd_IsDeclined()
    {
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 8, 17), At(12, 8, 18))));
    }

    [Fact]
    public void OvernightIntoWorkingMorning_IsPartlyOutside()
    {
        var invite = Timed(At(12, 6, 23), At(12, 7, 9));

        Assert.Equal(Decision.None, Decide(invite));
        Assert.Equal(Decision.Tentative, Decide(invite, Settings(partlyOutside: PartlyOutsidePolicy.Tentative)));
        Assert.Equal(Decision.Decline, Decide(invite, Settings(partlyOutside: PartlyOutsidePolicy.Decline)));
    }

    [Fact]
    public void OvernightBetweenTwoWorkingDays_IsEntirelyOutside()
    {
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 7, 22), At(12, 8, 6))));
    }

    [Fact]
    public void EndingExactlyAtHoursEnd_IsInside()
    {
        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 16), At(12, 8, 17))));
    }

    [Fact]
    public void PartlyOutsideDecline_DeclinesPartlyOutsideMeeting()
    {
        var invite = Timed(At(12, 7, 16, 30), At(12, 7, 17, 30));

        Assert.Equal(Decision.Decline, Decide(invite, Settings(partlyOutside: PartlyOutsidePolicy.Decline)));
    }

    [Fact]
    public void TentativeAction_MarksEntirelyOutsideMeetingTentative()
    {
        var invite = Timed(At(12, 12, 10), At(12, 12, 11));

        Assert.Equal(Decision.Tentative, Decide(invite, Settings(action: ResponseAction.Tentative)));
    }

    [Theory]
    [InlineData("Boss@Example.com")]
    [InlineData("boss@example.com")]
    public void AllowListedOrganizer_IsNotAnswered(string listed)
    {
        var settings = Settings(allow: new AllowList([listed], [], []));
        var invite = Timed(At(12, 12, 10), At(12, 12, 11), organizer: "boss@example.com");

        Assert.Equal(Decision.None, Decide(invite, settings));
        Assert.Equal(Decision.Decline, Decide(invite with { OrganizerAddress = "other@example.com" }, settings));
    }

    [Fact]
    public void AllowListedDomain_IsNotAnswered()
    {
        var settings = Settings(allow: new AllowList([], ["Example.com"], []));
        var invite = Timed(At(12, 12, 10), At(12, 12, 11), organizer: "someone@example.com");

        Assert.Equal(Decision.None, Decide(invite, settings));
        Assert.Equal(Decision.Decline, Decide(invite with { OrganizerAddress = "someone@sub.example.com" }, settings));
        Assert.Equal(Decision.Decline, Decide(invite with { OrganizerAddress = "someone@notexample.com" }, settings));
    }

    [Fact]
    public void AllowListedTitleWord_IsNotAnswered()
    {
        var settings = Settings(allow: new AllowList([], [], ["on-call"]));
        var invite = Timed(At(12, 12, 10), At(12, 12, 11), subject: "Weekend ON-CALL handover");

        Assert.Equal(Decision.None, Decide(invite, settings));
        Assert.Equal(Decision.Decline, Decide(invite with { Subject = "Weekend handover" }, settings));
    }

    [Fact]
    public void AllDay_OnlyDaysOff_IsDeclined()
    {
        Assert.Equal(Decision.Decline, Decide(AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 14))));
    }

    [Fact]
    public void AllDay_TouchingAWorkingDay_IsNotAnswered()
    {
        Assert.Equal(Decision.None, Decide(AllDay(new LocalDate(2026, 12, 7), new LocalDate(2026, 12, 8))));
        Assert.Equal(Decision.None, Decide(AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 15))));
    }

    [Fact]
    public void AllDay_TentativeAction_IsTentative()
    {
        var invite = AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 13));

        Assert.Equal(Decision.Tentative, Decide(invite, Settings(action: ResponseAction.Tentative)));
    }

    [Fact]
    public void AllDay_WithoutDates_IsNotAnswered()
    {
        var invite = AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 13)) with { AllDayStart = null };

        Assert.Equal(Decision.None, Decide(invite));
    }

    [Theory]
    [InlineData(PartlyOutsidePolicy.Decline)]
    [InlineData(PartlyOutsidePolicy.Tentative)]
    public void FullyInside_IsNotAnsweredUnderAnyPartlyOutsidePolicy(PartlyOutsidePolicy policy)
    {
        var settings = Settings(partlyOutside: policy);
        var everyDay = Weekdays8To5 with
        {
            Days = new HashSet<IsoDayOfWeek>(Enum.GetValues<IsoDayOfWeek>().Where(d => d != IsoDayOfWeek.None))
        };

        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 10), At(12, 8, 11)), settings));
        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 16), At(12, 8, 17)), settings));
        Assert.Equal(Decision.None, Decide(Timed(At(3, 8, 8), At(3, 8, 9)), settings, everyDay));
        Assert.Equal(Decision.None, Decide(Timed(At(11, 1, 8), At(11, 1, 9)), settings, everyDay));
    }

    [Fact]
    public void OvernightHours_EarlyMorningUsesPreviousDayWindow()
    {
        var nights = Weekdays8To5 with { Start = new LocalTime(22, 0), End = new LocalTime(6, 0) };

        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 5), At(12, 8, 5, 30)), hours: nights));
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 7, 5), At(12, 7, 5, 30)), hours: nights));
    }

    [Fact]
    public void AllDay_EndEqualToStartOnWorkingDay_IsNotAnswered()
    {
        var monday = new LocalDate(2026, 12, 7);

        Assert.Equal(Decision.None, Decide(AllDay(monday, monday)));
        Assert.Equal(Decision.Decline, Decide(AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 12))));
    }

    [Fact]
    public void AllowList_TrimsOrganizerAddress()
    {
        var settings = Settings(allow: new AllowList(["boss@example.com"], ["example.org"], []));
        var saturday = Timed(At(12, 12, 10), At(12, 12, 11));

        Assert.Equal(Decision.None, Decide(saturday with { OrganizerAddress = "  boss@example.com " }, settings));
        Assert.Equal(Decision.None, Decide(saturday with { OrganizerAddress = " someone@example.org  " }, settings));
    }

    [Fact]
    public void MissingOrganizerOrSubject_IsTreatedAsEmpty()
    {
        var settings = Settings(allow: new AllowList(["boss@example.com"], ["example.com"], ["on-call"]));
        var saturday = Timed(At(12, 12, 10), At(12, 12, 11));

        Assert.Equal(Decision.Decline, Decide(saturday with { OrganizerAddress = null!, Subject = null! }, settings));
        Assert.Equal(Decision.Decline, Decide(saturday with { OrganizerAddress = "", Subject = "" }, settings));
    }

    [Fact]
    public void EndBeforeStart_IsNotAnswered()
    {
        Assert.Equal(Decision.None, Decide(Timed(At(12, 12, 11), At(12, 12, 10))));
    }

    [Fact]
    public void ZeroLength_IsJudgedAsAPoint()
    {
        Assert.Equal(Decision.None, Decide(Timed(At(12, 8, 10), At(12, 8, 10))));
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 8, 18), At(12, 8, 18))));
        Assert.Equal(Decision.Decline, Decide(Timed(At(12, 12, 10), At(12, 12, 10))));
    }

    private static DecisionExplanation Explain(Invite invite, DeclineSettings? settings = null, WorkingHours? hours = null) =>
        new InviteDecider(settings ?? Settings()).Explain(invite, hours ?? Weekdays8To5);

    [Fact]
    public void Explain_SaturdayMeeting_NotWorkingDay()
    {
        var explanation = Explain(Timed(At(12, 12, 10), At(12, 12, 11)));

        Assert.Equal(new DecisionExplanation(Decision.Decline, DecisionReason.NotWorkingDay), explanation);
    }

    [Fact]
    public void Explain_EveningMeeting_AfterHours()
    {
        var explanation = Explain(Timed(At(12, 8, 18), At(12, 8, 19)));

        Assert.Equal(new DecisionExplanation(Decision.Decline, DecisionReason.AfterHours), explanation);
    }

    [Fact]
    public void Explain_EarlyMeeting_BeforeHours()
    {
        var explanation = Explain(Timed(At(12, 8, 6), At(12, 8, 7)), Settings(ResponseAction.Tentative));

        Assert.Equal(new DecisionExplanation(Decision.Tentative, DecisionReason.BeforeHours), explanation);
    }

    [Fact]
    public void Explain_MeetingEndingExactlyWhenHoursStart_BeforeHours()
    {
        Assert.Equal(DecisionReason.BeforeHours, Explain(Timed(At(12, 8, 7), At(12, 8, 8))).Reason);
        Assert.Equal(DecisionReason.AfterHours, Explain(Timed(At(12, 8, 17), At(12, 8, 18))).Reason);
    }

    [Fact]
    public void Explain_MeetingSpanningTheWholeDayOff_OutsideHours()
    {
        Assert.Equal(DecisionReason.OutsideHours, Explain(Timed(At(12, 8, 18), At(12, 9, 7))).Reason);
    }

    [Fact]
    public void Explain_AllDayOnWeekend_NotWorkingDay()
    {
        var explanation = Explain(AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 14)));

        Assert.Equal(new DecisionExplanation(Decision.Decline, DecisionReason.NotWorkingDay), explanation);
    }

    [Fact]
    public void Explain_HalfInside_PartlyOutside()
    {
        var explanation = Explain(Timed(At(12, 8, 16, 30), At(12, 8, 17, 30)), Settings(partlyOutside: PartlyOutsidePolicy.Tentative));

        Assert.Equal(new DecisionExplanation(Decision.Tentative, DecisionReason.PartlyOutside), explanation);
        Assert.Equal(
            new DecisionExplanation(Decision.None, DecisionReason.PartlyOutside),
            Explain(Timed(At(12, 8, 16, 30), At(12, 8, 17, 30))));
    }

    [Fact]
    public void Explain_FullyInside_Inside()
    {
        Assert.Equal(
            new DecisionExplanation(Decision.None, DecisionReason.Inside),
            Explain(Timed(At(12, 8, 10), At(12, 8, 11))));
    }

    [Fact]
    public void Explain_AllowedOrganizer_Allowed()
    {
        var allow = new AllowList(["organizer@example.com"], [], []);

        var explanation = Explain(Timed(At(12, 12, 10), At(12, 12, 11)), Settings(allow: allow));

        Assert.Equal(new DecisionExplanation(Decision.None, DecisionReason.Allowed), explanation);
    }

    [Fact]
    public void Explain_EndBeforeStart_NoTime()
    {
        Assert.Equal(
            new DecisionExplanation(Decision.None, DecisionReason.NoTime),
            Explain(Timed(At(12, 8, 11), At(12, 8, 10))));
    }

    [Fact]
    public void Decide_Unchanged_EqualsTheExplanationDecisionForEveryShape()
    {
        var allow = new AllowList(["organizer@example.com"], [], []);
        Invite[] invites =
        [
            Timed(At(12, 12, 10), At(12, 12, 11)),
            Timed(At(12, 8, 18), At(12, 8, 19)),
            Timed(At(12, 8, 6), At(12, 8, 7)),
            Timed(At(12, 8, 16, 30), At(12, 8, 17, 30)),
            Timed(At(12, 8, 10), At(12, 8, 11)),
            Timed(At(12, 8, 11), At(12, 8, 10)),
            Timed(At(12, 8, 10), At(12, 8, 10)),
            Timed(At(12, 8, 18), At(12, 8, 18)),
            Timed(At(12, 8, 18), At(12, 9, 7)),
            AllDay(new LocalDate(2026, 12, 12), new LocalDate(2026, 12, 14)),
            AllDay(new LocalDate(2026, 12, 11), new LocalDate(2026, 12, 13))
        ];
        foreach (var settings in new[]
                 {
                     Settings(), Settings(ResponseAction.Tentative, PartlyOutsidePolicy.Decline),
                     Settings(partlyOutside: PartlyOutsidePolicy.Tentative), Settings(allow: allow)
                 })
        {
            var decider = new InviteDecider(settings);
            foreach (var invite in invites)
            {
                Assert.Equal(decider.Explain(invite, Weekdays8To5).Decision, decider.Decide(invite, Weekdays8To5));
            }
        }
    }
}
