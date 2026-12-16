namespace AfterHoursDecline.Settings;

// The settings file as written, before defaults and checks. Properties are in the order of settings.example.yaml.
internal sealed class SettingsDocument
{
    public int? HorizonDays { get; set; }
    public int? PollMinutes { get; set; }
    public string? Action { get; set; }
    public string? PartlyOutside { get; set; }
    public string? Message { get; set; }
    public bool? HandleExistingInvites { get; set; }
    public int? MaxResponsesPerRun { get; set; }
    public AllowDto? Allow { get; set; }
    public List<UnavailableDto?>? Unavailable { get; set; }
    public ConnectionDto? Connection { get; set; }
}

internal sealed class AllowDto
{
    public List<string>? Organizers { get; set; }
    public List<string>? Domains { get; set; }
    public List<string>? TitleContains { get; set; }
}

internal sealed class UnavailableDto
{
    public List<string>? Days { get; set; }
    public string? Start { get; set; }
    public string? End { get; set; }
}

internal sealed class ConnectionDto
{
    public string? MicrosoftClientId { get; set; }
    public string? MicrosoftTenant { get; set; }
}
