namespace AfterHoursDecline.Running;

public sealed record RunResult(int Declined, int Tentative, int Failed, bool Skipped, int LeftAlone = 0)
{
    public int ExitCode => Skipped || Failed > 0 ? Constants.ExitFailed : Constants.ExitOk;
}
