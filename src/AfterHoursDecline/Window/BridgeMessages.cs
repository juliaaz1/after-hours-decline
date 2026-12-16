using System.Text.Json.Serialization;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;

namespace AfterHoursDecline.Window;

// A message from the page. Only the fields its type uses are read.
internal sealed class BridgeRequest
{
    public long? Id { get; set; }
    public string? Type { get; set; }
    // The nonce the page was served with.
    public string? Nonce { get; set; }
    public SettingsDocument? Document { get; set; }
    // UTC ticks as text, as the open, save and startFromDefaults replies gave them.
    public string? ExpectedLastWrite { get; set; }
    public bool? Enabled { get; set; }
    public bool? Dirty { get; set; }
}

// The answer to one request. Fields a type doesn't use are left out.
internal sealed class BridgeReply
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public long? Id { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Type { get; set; }

    public SettingsDocument? Document { get; set; }
    public List<FieldError>? Errors { get; set; }
    public bool? HasOwnComments { get; set; }
    public bool? Exists { get; set; }
    public string? LastWrite { get; set; }
    public FilePaths? Paths { get; set; }
    public bool? Saved { get; set; }
    // True when Start from the defaults stopped a running service.
    public bool? Stopped { get; set; }
    public bool? ChangedOnDisk { get; set; }

    // running, stopped, failed or attention, with the sentence for the status line.
    public string? State { get; set; }
    public string? Text { get; set; }
    public string? LastCheckUtc { get; set; }
    public int? Declined { get; set; }
    public int? Tentative { get; set; }
    public int? LeftAlone { get; set; }
    public int? Failed { get; set; }
    public int? PollMinutes { get; set; }
    public StatusHours? Hours { get; set; }
    // True when Run in the background is on for this copy and the service isn't running, except for a minute after a start from
    // this window replied that it was still starting.
    public bool? BackgroundOn { get; set; }
    public string? FolderError { get; set; }
    public string? DataFolder { get; set; }

    public string? Username { get; set; }
    public string? Protection { get; set; }
    public bool? SignedIn { get; set; }
    // Set only when signed in: true for a personal Microsoft account.
    public bool? Personal { get; set; }
    // missing, expired or mismatch when the saved sign-in can't be used, else left out.
    public string? SignIn { get; set; }
    public string? HoursReadAtUtc { get; set; }
    // The connection values set by environment variables on this computer.
    public List<EnvironmentValue>? ConnectionEnvironment { get; set; }
    public bool? Cancelled { get; set; }

    public bool? Available { get; set; }
    // True when Start and Stop can be used from this window.
    public bool? StartAvailable { get; set; }
    public string? Reason { get; set; }
    public bool? Enabled { get; set; }
    public bool? EnabledHere { get; set; }
    public string? OtherPath { get; set; }
    public bool? Running { get; set; }

    public string? CheckedAtUtc { get; set; }
    public int? HorizonDays { get; set; }
    public int? NeedAnswer { get; set; }
    public int? WouldAnswer { get; set; }
    public int? Cap { get; set; }
    public bool? OverCap { get; set; }
    public List<PreviewRowView>? Rows { get; set; }
    // Why the check could not run, in the words of a run's error. Left out when it ran.
    public string? Problem { get; set; }
}

internal sealed record FieldError(string Path, string Message);

internal sealed record FilePaths(string SettingsFile, string DataFolder);

// Value is the variable's value, trimmed.
internal sealed record EnvironmentValue(string Field, string Variable, string? Value);

// Subject and Organizer reach the page only. Action and Reason are the names of PreviewAction and DecisionReason.
internal sealed record PreviewRowView(
    string StartUtc,
    bool AllDay,
    string Subject,
    string Organizer,
    bool Series,
    string Action,
    string Reason,
    string? Day,
    string? Time);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BridgeRequest))]
[JsonSerializable(typeof(BridgeReply))]
internal sealed partial class BridgeJsonContext : JsonSerializerContext;
