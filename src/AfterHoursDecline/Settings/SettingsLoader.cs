using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AfterHoursDecline.Settings;

public sealed class SettingsException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public SettingsException(IReadOnlyList<string> errors)
        : base("Invalid settings: " + string.Join("; ", errors))
    {
        Errors = errors;
    }
}

public static class SettingsLoader
{
    public static DeclineSettings Load(string path)
    {
        SettingsDto dto;
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .Build();
            dto = deserializer.Deserialize<SettingsDto?>(File.ReadAllText(path)) ?? new SettingsDto();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException([$"Cannot read settings file {path}: {ex.Message}"]);
        }
        catch (YamlException ex)
        {
            throw new SettingsException([$"Cannot parse {path}: {ex.Message}"]);
        }

        var errors = new List<string>();
        var settings = Build(dto, errors);
        if (errors.Count > 0)
        {
            throw new SettingsException(errors);
        }
        return settings;
    }

    private static DeclineSettings Build(SettingsDto dto, List<string> errors)
    {
        var horizonDays = dto.HorizonDays ?? Constants.DefaultHorizonDays;
        CheckRange("horizonDays", horizonDays, Constants.MinHorizonDays, Constants.MaxHorizonDays, errors);
        var pollMinutes = dto.PollMinutes ?? Constants.DefaultPollMinutes;
        CheckRange("pollMinutes", pollMinutes, Constants.MinPollMinutes, Constants.MaxPollMinutes, errors);
        var maxResponses = dto.MaxResponsesPerRun ?? Constants.DefaultMaxResponsesPerRun;
        CheckRange("maxResponsesPerRun", maxResponses, Constants.MinMaxResponsesPerRun, Constants.MaxMaxResponsesPerRun, errors);

        var action = ParseEnum("action", dto.Action, ResponseAction.Decline, errors);
        var partlyOutside = ParseEnum("partlyOutside", dto.PartlyOutside, PartlyOutsidePolicy.Ignore, errors);

        var message = string.IsNullOrWhiteSpace(dto.Message) ? null : dto.Message;
        if (message is not null && message.Length > Constants.MaxMessageChars)
        {
            errors.Add($"message is {message.Length} characters but must be at most {Constants.MaxMessageChars}.");
        }

        var organizers = CleanList("allow.organizers", dto.Allow?.Organizers, errors);
        var domains = CleanList("allow.domains", dto.Allow?.Domains, errors);
        var titles = CleanList("allow.titleContains", dto.Allow?.TitleContains, errors);
        foreach (var domain in domains.Where(d => d.Contains(Constants.EmailSeparator)))
        {
            errors.Add($"allow.domains entry '{domain}' must be a domain without '{Constants.EmailSeparator}'. Put email addresses in allow.organizers.");
        }

        return new DeclineSettings(
            horizonDays,
            pollMinutes,
            action,
            partlyOutside,
            message,
            dto.HandleExistingInvites ?? false,
            maxResponses,
            new AllowList(organizers, domains, titles));
    }

    private static List<string> CleanList(string name, List<string>? values, List<string> errors)
    {
        var result = new List<string>();
        foreach (var value in values ?? [])
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"{name} has an empty entry.");
            }
            else
            {
                result.Add(value.Trim());
            }
        }
        return result;
    }

    private static T ParseEnum<T>(string name, string? text, T fallback, List<string> errors) where T : struct, Enum
    {
        if (text is null)
        {
            return fallback;
        }
        if (Enum.GetNames<T>().Any(n => n.Equals(text, StringComparison.OrdinalIgnoreCase))
            && Enum.TryParse<T>(text, true, out var value))
        {
            return value;
        }
        errors.Add($"{name} '{text}' is not one of: {string.Join(", ", Enum.GetNames<T>())}.");
        return fallback;
    }

    private static void CheckRange(string name, int value, int min, int max, List<string> errors)
    {
        if (value < min || value > max)
        {
            errors.Add($"{name} is {value} but must be between {min} and {max}.");
        }
    }

    private sealed class SettingsDto
    {
        public int? HorizonDays { get; set; }
        public int? PollMinutes { get; set; }
        public string? Action { get; set; }
        public string? PartlyOutside { get; set; }
        public string? Message { get; set; }
        public bool? HandleExistingInvites { get; set; }
        public int? MaxResponsesPerRun { get; set; }
        public AllowDto? Allow { get; set; }
    }

    private sealed class AllowDto
    {
        public List<string>? Organizers { get; set; }
        public List<string>? Domains { get; set; }
        public List<string>? TitleContains { get; set; }
    }
}
