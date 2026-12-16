using NodaTime;

namespace AfterHoursDecline;

public static class Constants
{
    public const string AccountKey = "owner";
    public const string SettingsPathEnv = "AHD_SETTINGS";
    public const string DefaultSettingsPath = "./settings.yaml";
    public const string DataDirEnv = "AHD_DATA_DIR";
    public const string DefaultDataDir = "./data";

    public const string SettingsWriterHeader = "# Written by the after-hours decline settings window.";
    public const string SettingsBackupExtension = ".bak";
    public const string SettingsNewLine = "\n";
    public const char LineFeed = '\n';
    public const char CarriageReturn = '\r';
    public const int FirstLineSplitParts = 2;
    public const int SettingsIndent = 2;
    public const int SettingsLineWidth = int.MaxValue;
    public const int SettingsMaxSimpleKeyLength = 1024;
    public const string SettingsPlainSymbols = " -_./@'()+&";
    public static readonly IReadOnlyList<string> SettingsYamlKeywords =
        Array.AsReadOnly(["null", "true", "false", "yes", "no", "on", "off", "y", "n"]);
    public const string SettingsSaveFailed = "The settings could not be saved. ";
    public const string DefaultAction = "decline";
    public const string DefaultPartlyOutside = "ignore";
    public const string DefaultMessage =
        "Thanks for the invite. This is outside my working hours, so I can't make it. Could we find a time during my working day?";

    public const int DefaultHorizonDays = 60;
    public const int DefaultPollMinutes = 5;
    public const int DefaultMaxResponsesPerRun = 20;
    public const int MinHorizonDays = 1;
    public const int MaxHorizonDays = 365;
    public const int MinPollMinutes = 1;
    public const string SettingsReloadedMessage = "Settings reloaded";
    public const string LogOnceKeySeparator = ":";
    public const string SettingsNotReloadedError = "Settings not reloaded, keeping the old settings: {Error}";
    public const string SettingsNotReloadedReason = "Settings not reloaded, keeping the old settings: {Reason}";
    public const string RunFailedMessage = "Run failed: {Reason}";
    public const int MaxPollMinutes = 60;
    public const int MinMaxResponsesPerRun = 1;
    public const int MaxMaxResponsesPerRun = 500;
    public const int MaxMessageChars = 1000;
    public const string UnavailableTimeFormat = "HH':'mm";
    public const string EndOfDayTime = "24:00";
    public const string MidnightTime = "00:00";
    public static readonly IReadOnlyDictionary<string, IsoDayOfWeek> DayNames =
        new Dictionary<string, IsoDayOfWeek>(StringComparer.OrdinalIgnoreCase)
        {
            ["mon"] = IsoDayOfWeek.Monday,
            ["tue"] = IsoDayOfWeek.Tuesday,
            ["wed"] = IsoDayOfWeek.Wednesday,
            ["thu"] = IsoDayOfWeek.Thursday,
            ["fri"] = IsoDayOfWeek.Friday,
            ["sat"] = IsoDayOfWeek.Saturday,
            ["sun"] = IsoDayOfWeek.Sunday
        };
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
    public const string SettingsIgnoredWarning = "Warning: the settings file has errors, so sign-in uses environment variables only.";
    public const string DefaultMsTenant = "organizations";
    public const string ConsumersTenant = "consumers";
    public const string CommonTenant = "common";
    public const string ConsumersRealm = "9188040d-6c67-4c5b-b112-36a304b66dad";
    public const string MsalAccountSection = "Account";
    public const string MsalAccessTokenSection = "AccessToken";
    public static readonly IReadOnlyList<string> MsalCredentialSections = Array.AsReadOnly(["AccessToken", "RefreshToken", "IdToken"]);
    public const string MsalClientIdField = "client_id";
    public const string MsalRealmField = "realm";
    public const string MsalCachedAtField = "cached_at";
    public const string MsalUsernameField = "username";
    public const string NoSavedSignInMessage = $"No cached sign-in. Run: {CommandSignIn}";
    public const string SignInExpiredMessage = $"The sign-in has expired. Run: {CommandSignIn}";
    public const string SignInMismatchMessage = $"The saved sign-in was made with another app ID or tenant. Run: {CommandSignIn}";
    public const int EncryptionKeyBytes = 32;
    public const string TokenFilePrefix = "tokens-";
    public const string TokenFileExtension = ".bin";
    public const string ProtectedTokenFileExtension = ".protected";
    public const string TokenProtectionEnv = "AHD_TOKEN_PROTECTION";
    public const string TokenProtectionAuto = "auto";
    public const string TokenProtectionKey = "key";
    public const string ProtectedStoreName = "after-hours-decline";
    public const string ProtectionCheckNamePrefix = "protection-check-";
    public const int ProtectionCheckRandomBytes = 16;
    public const string LinuxKeyringCollection = "default";
    public const string LinuxKeyringLabel = "after-hours-decline sign-in";
    public const string LinuxKeyringApplicationAttribute = "application";
    public const string LinuxKeyringItemAttribute = "item";
    public const string KeychainFolderSeparator = "-";
    public const int KeychainFolderHashChars = 12;
    public const string WindowsProtectionName = "Windows";
    public const string MacProtectionName = "the macOS Keychain";
    public const string LinuxProtectionName = "the keyring";
    public const string KeyProtectionName = "your encryption key";
    public const string ProtectionUnavailableFormat = "Saved sign-ins can't be protected with {0}. Set {1} as the setup guide describes.";
    public const string WindowsProtectionEntropy = "after-hours-decline sign-in";
    public const string TempFileExtension = ".tmp";
    public const int TempFileRandomBytes = 8;
    public const int ReplaceFileAttempts = 10;
    public const int ReplaceFileRetryMilliseconds = 100;
    public const string WriteCheckFilePrefix = "write-check-";
    public const string GuidFileFormat = "N";
    public const int WriteCheckBufferBytes = 1;
    public const int SharingViolationHResult = unchecked((int)0x80070020);
    public const int AccessDeniedHResult = unchecked((int)0x80070005);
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
    public const int BytesPerMegabyte = 1024 * 1024;
    public const long MaxGraphResponseBytes = 20L * BytesPerMegabyte;
    public const string ResponseTooLargeFormat = "Microsoft's reply was larger than {0} MB, so it was not read.";
    public const string SecureStorageFailedMessage =
        "After-hours decline couldn't use this computer's secure storage. Unlock the keychain or check the encryption key, then try again.";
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
    public const string CommandSettings = "settings";
    public const string SelfTestFlag = "--self-test";
    public const string UnknownArgumentFormat = "Unexpected argument '{0}' after '{1}'.";
    public const int ExitOk = 0;
    public const int ExitFailed = 1;
    public const int ExitSettings = 2;

    public const string StatusFileName = "status.json";
    public const string StatusTimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
    public const string StatusWriteFailed = "The status file could not be written: {Reason}";
    public const string SignInMissingStatus = "missing";
    public const string SignInExpiredStatus = "expired";
    public const string SignInMismatchStatus = "mismatch";
    public const string LogFileName = "after-hours-decline.log";
    public const string LogRollSuffix = ".1";
    public const long LogMaxBytes = 1_048_576;
    public const string LogTimestampFormat = "yyyy-MM-dd HH:mm:ss";
    public const string LogNewLine = "\n";
    public const string ConsoleTimestampFormat = "HH:mm:ss ";
    public const string OverCapProblem = "This run would send {0} answers, more than " + Settings.SettingNames.MaxResponsesPerRun + " ({1}), so it sent none.";
    public const string WorkingHoursHelpUrl = "https://github.com/juliaaz1/after-hours-decline/blob/main/docs/SETUP.md#working-hours";
    public const string ClockSkewProblem = "The computer clock is off by {0} minutes from Microsoft's clock, so this run answered nothing.";
}
