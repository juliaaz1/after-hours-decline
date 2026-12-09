namespace AfterHoursDecline;

public static class Constants
{
    public const string AccountKey = "owner";
    public const string SettingsPathEnv = "AHD_SETTINGS";
    public const string DefaultSettingsPath = "./settings.yaml";
    public const string DataDirEnv = "AHD_DATA_DIR";
    public const string DefaultDataDir = "./data";

    public const int DefaultHorizonDays = 60;
    public const int DefaultPollMinutes = 5;
    public const int DefaultMaxResponsesPerRun = 20;
    public const int MinHorizonDays = 1;
    public const int MaxHorizonDays = 365;
    public const int MinPollMinutes = 1;
    public const int MaxPollMinutes = 60;
    public const int MinMaxResponsesPerRun = 1;
    public const int MaxMaxResponsesPerRun = 500;
    public const int MaxMessageChars = 1000;
    public const char EmailSeparator = '@';
    public static readonly string[] YamlNullScalars = ["", "~", "null", "Null", "NULL"];
    public const string YamlStrTag = "tag:yaml.org,2002:str";
    public const string YamlIntTag = "tag:yaml.org,2002:int";
    public const string YamlFloatTag = "tag:yaml.org,2002:float";
    public const string YamlBoolTag = "tag:yaml.org,2002:bool";
    public const string MicrosoftUtcZone = "tzone://Microsoft/Utc";

    public const string EncryptionKeyEnv = "AHD_ENCRYPTION_KEY";
    public const string MsClientIdEnv = "AHD_MS_CLIENT_ID";
    public const string MsTenantEnv = "AHD_MS_TENANT";
    public const string DefaultMsTenant = "organizations";
    public const int EncryptionKeyBytes = 32;
    public const string TokenFilePrefix = "tokens-";
    public const string TokenFileExtension = ".bin";
    public const string TempFileExtension = ".tmp";
    public const UnixFileMode PrivateFolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    public const UnixFileMode PrivateFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    public const string LoopbackRedirectUri = "http://localhost";
    public const string MsAuthorityBase = "https://login.microsoftonline.com/";
    public const string GraphHost = "graph.microsoft.com";
    public const string CalendarsScope = "Calendars.ReadWrite";
    public const string MailboxSettingsScope = "MailboxSettings.Read";
    public const string AadstsCodePattern = @"AADSTS\d+";

    public const string GraphPreferHeader = "Prefer";
    public const string GraphPreferUtc = "outlook.timezone=\"UTC\"";
    public const string GraphUtcTimeZone = "UTC";
    public const int GraphPageSize = 200;
    public const int GraphMaxPages = 50;
    public const string GraphDateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss";
    public const string GraphBaseUrl = "https://graph.microsoft.com/v1.0/";
    public const string GraphCalendarViewPath = "me/calendarView";
    public const string GraphEventsPath = "me/events/";
    public const string GraphInstancesSegment = "/instances";
    public const string GraphDeclineSegment = "/decline";
    public const string GraphTentativeSegment = "/tentativelyAccept";
    public const string GraphWorkingHoursPath = "me/mailboxSettings/workingHours";
    public const string GraphStartDateTimeParam = "startDateTime";
    public const string GraphEndDateTimeParam = "endDateTime";
    public const string GraphSelectParam = "$select";
    public const string GraphTopParam = "$top";
    public const string GraphNextLinkField = "@odata.nextLink";
    public const string GraphCommentField = "Comment";
    public const string GraphSendResponseField = "SendResponse";
    public const string GraphJsonContentType = "application/json";
    public const string GraphClientRequestIdHeader = "client-request-id";
    public const string GraphUserAgent = "after-hours-decline";
    public const string BearerScheme = "Bearer";
    public const string GraphDateHeader = "Date";
    public const string GraphRetryAfterHeader = "Retry-After";
    public const string GraphRetryAttemptHeader = "Retry-Attempt";
    public static readonly int[] GraphRetryStatuses = [429, 503, 504];
    public const int GraphTooManyRequestsStatus = 429;
    public const int GraphUnavailableStatus = 503;
    public const int GraphMaxRetries = 3;
    public const int GraphRetryDelaySeconds = 3;
    public const int GraphMaxRetryDelaySeconds = 180;
    public const int GraphAttemptTimeoutSeconds = 100;
    public const int GraphMaxRedirects = 5;
    public const int GraphConnectionLifetimeMinutes = 1;
    public const string GraphItemNotFoundCode = "ErrorItemNotFound";
    public const int GraphNotFoundStatus = 404;
    public const int MaxClockSkewMinutes = 5;
    public static readonly string[] GraphInviteCheckFields = ["responseStatus", "start", "end", "isCancelled", "isAllDay"];
    public static readonly string[] GraphSeriesCheckFields = ["responseStatus", "isCancelled", "changeKey"];
    public static readonly string[] GraphSeriesMasterFields = ["start", "end", "changeKey", "responseStatus", "isCancelled"];
    public static readonly string[] GraphSeriesInstanceFields =
    [
        "id", "createdDateTime", "subject", "organizer", "start", "end", "isAllDay", "isOrganizer", "isCancelled",
        "responseRequested", "responseStatus", "type", "seriesMasterId"
    ];
    public const int SeriesCheckDays = 366;
    public const int SeriesFallbackDays = 7;

    public const string FirstRunFileName = "first-run.txt";
    public const char FirstRunSeparator = ' ';
    public const string RunLockFileName = "run.lock";
    public const string WorkingHoursTimeFormat = "HH:mm";
    public const string WorkingHoursPrefix = "Working hours: ";
    public const string MaxResponsesPerRunKey = "maxResponsesPerRun";
    public const string DryRunDateTimeFormat = "uuuu-MM-dd HH:mm";
    public const string DryRunDateFormat = "uuuu-MM-dd";
    public const string DryRunAllDay = "all day";
    public const string DryRunDecline = "decline";
    public const string DryRunTentative = "tentative";
    public const string DryRunHeld = "held";
    public const string DryRunSeries = "series";

    public const string CommandRun = "run";
    public const string CommandOnce = "once";
    public const string CommandDryRun = "dry-run";
    public const string CommandSignIn = "sign-in";
    public const string HelpFlag = "--help";
    public const string DeviceCodeFlag = "--device-code";
    public const int ExitOk = 0;
    public const int ExitFailed = 1;
    public const int ExitSettings = 2;
}
