namespace AfterHoursDecline.Window;

public static class BridgeConstants
{
    public const string BackgroundElsewhere =
        "Run in the background uses the settings and data in the program's folder, {0}. Open the settings window from that folder to use it.";
    public const string ExeUnknown = "The program's location is unknown, so it can't run in the background.";
    public const string FolderParentMissing = "The data folder {0} can't be made because {1} doesn't exist.";
    public const string FolderCannotBeMade = "The data folder {0} can't be made. Check that this user can write to {1}.";
    public const string FolderIsFile = "The data folder {0} is a file. Move or rename that file so the folder can be made.";
    public const string FolderNotWritable = "The data folder {0} can't be written. Check that this user can write to it.";
    public const int NonceBytes = 32;

    public const string TypeOpen = "open";
    public const string TypeValidate = "validate";
    public const string TypeSave = "save";
    public const string TypeStartFromDefaults = "startFromDefaults";
    public const string TypeStatus = "status";
    public const string TypeAccount = "account";
    public const string TypeSignIn = "signIn";
    public const string TypeCancelSignIn = "cancelSignIn";
    public const string TypeSignOut = "signOut";
    public const string TypeBackground = "background";
    public const string TypeSetBackground = "setBackground";
    public const string TypeStart = "start";
    public const string TypeStop = "stop";
    public const string TypePreview = "preview";
    public const string TypeOpenHelp = "openHelp";
    public const string ReplyHello = "hello";

    public const string StateRunning = "running";
    public const string StateStopped = "stopped";
    public const string StateFailed = "failed";
    public const string StateAttention = "attention";
    public const int StalePolls = 2;
    public const int StaleMinimumMinutes = 5;

    public const int SignInTimeoutMinutes = 5;
    public const int PreviewCheckTimeoutSeconds = 120;
    public const int StartWaitMilliseconds = 5000;
    public const int StartPollMilliseconds = 250;
    public const int StatusTimeSlackSeconds = 1;
    public const int StartingGraceSeconds = 60;

    public const string UnknownRequest = "Unknown request.";
    public const string BadRequest = "The request could not be read.";
    public const string NotFromThePage = "The request did not come from the settings page.";
    public const string SignInCancelled = "Sign-in cancelled";
    public const string SignInTimedOut = "Sign-in timed out after {0} minutes. Try again.";
    public const string SignInBusy = "Another sign-in is still open.";
    public const string SignInFailed = "Sign-in failed: {0}";
    public const string SignInAppIdMissing = "Enter the application ID under Account, Connection, and save.";
    public const string StillRunning =
        "The service is still running, so you can't sign in now. Stop it on the General page and try again.";
    public const string PreviewBusy = "A check is already running.";
    public const string SignInInProgress = "A sign-in is in progress.";
    public const string PreviewTimedOut = "The check took longer than {0} seconds. Try again.";
    public const string StopFailed = "After-hours decline could not be stopped.";
    public const string DefaultsNotWritten = "After-hours decline could not be stopped, so your settings file was left as it is.";
    public const string BackgroundOnFailed = "Could not turn on running in the background: {0}";
    public const string BackgroundOffFailed = "Could not turn off running in the background: {0}";
    public const string BackgroundOnStartFailed = "Run in the background is on, but after-hours decline could not start: {0}";
    public const string StoppedAfterStart = "After-hours decline stopped right after starting. See the log file.";
    public const string StoppedAfterStartReason = "After-hours decline stopped right after starting. {0}";
    public const string RequestFailed = "Settings window request {Type} failed: {Reason}";
    public const string ServiceNotStartedAgain = "The service could not be started again after the sign-in change: {Reason}";

    public const string MicrosoftAppIdPath = "connection.microsoftClientId";
    public const string MicrosoftAppIdNeeded = "Enter the Microsoft app ID. After-hours decline needs it to read your calendar.";
    public const string MicrosoftClientIdField = "microsoftClientId";
    public const string MicrosoftTenantField = "microsoftTenant";

    public const string StatusRunningMinutes = "Running. Last checked {0} minutes ago.";
    public const string StatusRunningOneMinute = "Running. Last checked 1 minute ago.";
    public const string StatusRunningUnderAMinute = "Running. Last checked less than a minute ago.";
    public const string StatusRunningWaiting = "Running. Waiting for the first check.";
    public const string StatusRunningStaleMinutes = "Running. No check has finished in {0} minutes.";
    public const string StatusRunningStaleOneMinute = "Running. No check has finished in 1 minute.";
    public const string StatusStopped = "Stopped.";
    public const string StatusSignIn = "The sign-in has expired. Sign in again on the Account page.";
    public const string StatusSettingsError = "Settings don't load: {0}";
    public const string StatusCheckFailed = "The last check failed: {0}";
    public const string StatusSomeNotSent = "some answers were not sent.";

    public const string FieldPathPattern = @"^(?<path>[a-z][A-Za-z]*(?:\[\d+\])?(?:\.[a-z][A-Za-z]*)*)(?=[ .])";
    public const string PathGroup = "path";

    internal static readonly IReadOnlyList<EnvironmentValue> ConnectionVariables = Array.AsReadOnly(
    [
        new EnvironmentValue(MicrosoftClientIdField, Constants.MsClientIdEnv, null),
        new EnvironmentValue(MicrosoftTenantField, Constants.MsTenantEnv, null)
    ]);
}
