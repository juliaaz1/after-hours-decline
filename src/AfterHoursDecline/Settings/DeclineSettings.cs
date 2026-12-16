using AfterHoursDecline.Hours;

namespace AfterHoursDecline.Settings;

public enum ResponseAction
{
    Decline,
    Tentative
}

public enum PartlyOutsidePolicy
{
    Ignore,
    Tentative,
    Decline
}

public sealed record AllowList(
    IReadOnlyList<string> Organizers,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> TitleContains);

public sealed record DeclineSettings(
    int HorizonDays,
    int PollMinutes,
    ResponseAction Action,
    PartlyOutsidePolicy PartlyOutside,
    string? Message,
    bool HandleExistingInvites,
    int MaxResponsesPerRun,
    AllowList Allow,
    ConnectionSettings? Connection = null)
{
    public IReadOnlyList<UnavailableBlock> Unavailable { get; init; } = [];
}

public sealed record ConnectionSettings(string? MicrosoftClientId, string? MicrosoftTenant);
