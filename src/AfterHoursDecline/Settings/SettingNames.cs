using System.Globalization;

namespace AfterHoursDecline.Settings;

// The names of the settings in settings.yaml, as errors and field paths use them.
public static class SettingNames
{
    public const string HorizonDays = "horizonDays";
    public const string PollMinutes = "pollMinutes";
    public const string Action = "action";
    public const string PartlyOutside = "partlyOutside";
    public const string Message = "message";
    public const string HandleExistingInvites = "handleExistingInvites";
    public const string MaxResponsesPerRun = "maxResponsesPerRun";
    public const string Allow = "allow";
    public const string Organizers = "organizers";
    public const string Domains = "domains";
    public const string TitleContains = "titleContains";
    public const string Unavailable = "unavailable";
    public const string Days = "days";
    public const string Start = "start";
    public const string End = "end";
    public const string Connection = "connection";
    public const string MicrosoftClientId = "microsoftClientId";
    public const string MicrosoftTenant = "microsoftTenant";

    public const string Separator = ".";
    private const string ItemFormat = "{0}[{1}]";

    // A setting inside another, such as allow.organizers.
    public static string Field(string parent, string name) => parent + Separator + name;

    // An item of a list setting, such as allow[0].
    public static string Item(string list, int index) => string.Format(CultureInfo.InvariantCulture, ItemFormat, list, index);
}
