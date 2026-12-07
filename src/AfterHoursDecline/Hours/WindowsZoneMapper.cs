using NodaTime;
using NodaTime.TimeZones;

namespace AfterHoursDecline.Hours;

public static class WindowsZoneMapper
{
    public static DateTimeZone Resolve(string outlookZoneName)
    {
        var name = outlookZoneName?.Trim() ?? string.Empty;
        if (name.Length > 0)
        {
            var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(name);
            if (zone is not null)
            {
                return zone;
            }
            if (TzdbDateTimeZoneSource.Default.WindowsMapping.PrimaryMapping.TryGetValue(name, out var ianaId))
            {
                return DateTimeZoneProviders.Tzdb[ianaId];
            }
        }
        throw new DeclineConfigurationException(
            $"The Outlook working hours time zone '{name}' isn't recognised. Choose a standard time zone in your Outlook working hours.");
    }
}
