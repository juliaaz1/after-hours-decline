using NodaTime;
using NodaTime.TimeZones;

namespace AfterHoursDecline.Hours;

public static class WindowsZoneMapper
{
    public static DateTimeZone Resolve(string outlookZoneName)
    {
        var name = outlookZoneName?.Trim() ?? string.Empty;
        if (name.Equals(Constants.MicrosoftUtcZone, StringComparison.OrdinalIgnoreCase))
        {
            return DateTimeZone.Utc;
        }
        if (name.Length > 0)
        {
            var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(name);
            if (zone is not null)
            {
                return zone;
            }
            var windowsId = TzdbDateTimeZoneSource.Default.WindowsMapping.PrimaryMapping.Keys
                .FirstOrDefault(key => key.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (windowsId is not null)
            {
                return DateTimeZoneProviders.Tzdb[TzdbDateTimeZoneSource.Default.WindowsMapping.PrimaryMapping[windowsId]];
            }
        }
        throw new DeclineConfigurationException(
            $"The Outlook working hours time zone '{name}' isn't recognised. Choose a standard time zone in your Outlook working hours.");
    }
}
