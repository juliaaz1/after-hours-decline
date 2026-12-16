using AfterHoursDecline.Deciding;
using NodaTime;

namespace AfterHoursDecline.Running;

public enum PreviewAction
{
    Decline,
    Tentative,
    DeclineSeries,
    TentativeSeries,
    LeaveAlone,
    Wait
}

// Subject and Organizer are for display in the window only and are never logged or saved.
// Day is the ISO day name for NotWorkingDay. Time is HH:mm of the working-hours edge for BeforeHours and AfterHours.
public sealed record PreviewRow(
    Instant Start,
    bool AllDay,
    string Subject,
    string Organizer,
    bool Series,
    PreviewAction Action,
    DecisionReason Reason,
    string? Day,
    string? Time);

// NeedAnswer counts the pending invites read and WouldAnswer the answers a real run sends.
public sealed record PreviewResult(
    string CheckedAtUtc,
    int HorizonDays,
    int NeedAnswer,
    int WouldAnswer,
    int Cap,
    bool OverCap,
    IReadOnlyList<PreviewRow> Rows,
    StatusHours? Hours,
    string? Problem,
    SignInFailure? SignIn);
