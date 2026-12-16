using AfterHoursDecline.Hours;

namespace AfterHoursDecline.Running;

// Problem is the error text of the failure that skipped the run, or the over-the-cap sentence. Hours is the working hours read in the run.
public sealed record RunResult(
    int Declined,
    int Tentative,
    int Failed,
    bool Skipped,
    int LeftAlone = 0,
    string? Problem = null,
    SignInFailure? SignIn = null,
    WorkingHours? Hours = null)
{
    public int ExitCode => Skipped || Failed > 0 ? Constants.ExitFailed : Constants.ExitOk;
}
