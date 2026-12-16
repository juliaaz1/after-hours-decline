namespace AfterHoursDecline.Running;

public static class ExitCodes
{
    public static int Cancelled(string command) =>
        command is Constants.CommandOnce or Constants.CommandDryRun ? Constants.ExitFailed : Constants.ExitOk;
}
