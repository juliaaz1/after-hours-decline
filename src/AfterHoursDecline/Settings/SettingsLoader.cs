using AfterHoursDecline.Hours;
using System.Runtime.Serialization;
using NodaTime;
using NodaTime.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YamlDotNet.Serialization.NodeDeserializers;

namespace AfterHoursDecline.Settings;

public sealed class SettingsException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public bool ReadFailed { get; }

    public SettingsException(IReadOnlyList<string> errors, bool readFailed = false)
        : base("Invalid settings: " + string.Join("; ", errors))
    {
        Errors = errors;
        ReadFailed = readFailed;
    }
}

public static class SettingsLoader
{
    private static readonly LocalTimePattern TimePattern = LocalTimePattern.CreateWithInvariantCulture(Constants.UnavailableTimeFormat);

    public static DeclineSettings Load(string path) => Load(path, ReadText(path));

    internal static string ReadText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsException([$"Cannot read settings file {path}: {ex.Message}"], readFailed: true);
        }
    }

    // Checks text read from the file at path. The path appears only in error messages.
    internal static DeclineSettings Load(string path, string text)
    {
        SettingsDocument dto;
        var errors = new List<string>();
        try
        {
            dto = ReadDto(text);
            CheckKeysHaveValues(text, errors);
        }
        catch (YamlException ex) when ((ex as TagMismatchException ?? ex.InnerException as TagMismatchException) is { } tag)
        {
            var key = KeyAt(text, tag.Start) ?? "A setting";
            throw new SettingsException(
            [
                $"Cannot parse {path} at line {tag.Start.Line}, column {tag.Start.Column}: "
                + $"{key} has a YAML tag that doesn't match its type. Remove the tag."
            ]);
        }
        catch (YamlException ex)
        {
            var reason = ex.InnerException?.Message ?? ex.Message;
            throw new SettingsException([$"Cannot parse {path} at line {ex.Start.Line}, column {ex.Start.Column}: {reason}"]);
        }

        var settings = Build(dto, errors);
        if (errors.Count > 0)
        {
            throw new SettingsException(errors);
        }
        return settings;
    }

    // Reads the text without checking values. Throws YamlException when it doesn't parse.
    internal static SettingsDocument ReadDto(string text)
    {
        var deserializer = new StaticDeserializerBuilder(new SettingsYamlContext())
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithDuplicateKeyChecking()
            .WithTypeInspector(inner => new SettingNameInspector(inner))
            .WithNodeDeserializer(new ShapeCheck(), s => s.After<NullNodeDeserializer>())
            .WithNodeTypeResolver(new TagCheck(), s => s.OnTop())
            .Build();
        return deserializer.Deserialize<SettingsDocument?>(text) ?? new SettingsDocument();
    }

    private static DeclineSettings Build(SettingsDocument dto, List<string> errors)
    {
        var horizonDays = dto.HorizonDays ?? Constants.DefaultHorizonDays;
        CheckRange(SettingNames.HorizonDays, horizonDays, Constants.MinHorizonDays, Constants.MaxHorizonDays, errors);
        var pollMinutes = dto.PollMinutes ?? Constants.DefaultPollMinutes;
        CheckRange(SettingNames.PollMinutes, pollMinutes, Constants.MinPollMinutes, Constants.MaxPollMinutes, errors);
        var maxResponses = dto.MaxResponsesPerRun ?? Constants.DefaultMaxResponsesPerRun;
        CheckRange(SettingNames.MaxResponsesPerRun, maxResponses, Constants.MinMaxResponsesPerRun, Constants.MaxMaxResponsesPerRun, errors);

        var action = ParseEnum(SettingNames.Action, dto.Action, ResponseAction.Decline, errors);
        var partlyOutside = ParseEnum(SettingNames.PartlyOutside, dto.PartlyOutside, PartlyOutsidePolicy.Ignore, errors);

        var message = string.IsNullOrWhiteSpace(dto.Message) ? null : dto.Message;
        if (message is not null && message.Length > Constants.MaxMessageChars)
        {
            errors.Add($"{SettingNames.Message} is {message.Length} characters but must be at most {Constants.MaxMessageChars}.");
        }

        var organizers = CleanList(AllowField(SettingNames.Organizers), dto.Allow?.Organizers, errors);
        var domains = CleanList(AllowField(SettingNames.Domains), dto.Allow?.Domains, errors);
        var titles = CleanList(AllowField(SettingNames.TitleContains), dto.Allow?.TitleContains, errors);
        foreach (var domain in domains.Where(d => d.Contains(Constants.EmailSeparator)))
        {
            errors.Add(
                $"{AllowField(SettingNames.Domains)} entry '{domain}' must be a domain without '{Constants.EmailSeparator}'. "
                + $"Put email addresses in {AllowField(SettingNames.Organizers)}.");
        }

        var unavailable = ReadUnavailable(dto.Unavailable, errors);

        return new DeclineSettings(
            horizonDays,
            pollMinutes,
            action,
            partlyOutside,
            message,
            dto.HandleExistingInvites ?? false,
            maxResponses,
            new AllowList(organizers, domains, titles),
            dto.Connection is { } connection
                ? new ConnectionSettings(NullIfBlank(connection.MicrosoftClientId), NullIfBlank(connection.MicrosoftTenant))
                : null)
        {
            Unavailable = unavailable
        };
    }

    private static List<UnavailableBlock> ReadUnavailable(List<UnavailableDto?>? items, List<string> errors)
    {
        var result = new List<UnavailableBlock>();
        for (var i = 0; i < (items?.Count ?? 0); i++)
        {
            var name = SettingNames.Item(SettingNames.Unavailable, i);
            if (items![i] is not { } item)
            {
                errors.Add($"{name} has no value.");
                continue;
            }
            var before = errors.Count;
            var days = ReadDays(SettingNames.Field(name, SettingNames.Days), item.Days, errors);
            var start = ReadTime(SettingNames.Field(name, SettingNames.Start), item.Start, errors);
            var endText = item.End?.Trim();
            var end = endText is Constants.EndOfDayTime or Constants.MidnightTime
                ? null
                : ReadTime(SettingNames.Field(name, SettingNames.End), item.End, errors);
            if (start is { } from && end is { } to && to <= from)
            {
                errors.Add($"{SettingNames.Field(name, SettingNames.End)} must be later than start.");
            }
            if (errors.Count == before)
            {
                result.Add(new UnavailableBlock(days, start!.Value, end));
            }
        }
        return result;
    }

    private static HashSet<IsoDayOfWeek> ReadDays(string name, List<string>? values, List<string> errors)
    {
        var days = new HashSet<IsoDayOfWeek>();
        if (values is null || values.Count == 0)
        {
            errors.Add($"{name} has no days.");
            return days;
        }
        foreach (var value in values)
        {
            if (value is not null && Constants.DayNames.TryGetValue(value.Trim(), out var day))
            {
                days.Add(day);
            }
            else
            {
                errors.Add($"{name} entry '{value}' is not a day. Use mon, tue, wed, thu, fri, sat or sun.");
            }
        }
        return days;
    }

    private static LocalTime? ReadTime(string name, string? text, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add($"{name} is missing.");
            return null;
        }
        var parsed = TimePattern.Parse(text.Trim());
        if (parsed.Success)
        {
            return parsed.Value;
        }
        errors.Add($"{name} '{text}' is not a time like 09:00.");
        return null;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string AllowField(string name) => SettingNames.Field(SettingNames.Allow, name);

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

    private static void CheckKeysHaveValues(string text, List<string> errors)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        if (stream.Documents.FirstOrDefault()?.RootNode is YamlMappingNode root)
        {
            CheckKeysHaveValues(root, string.Empty, errors);
        }
    }

    private static void CheckKeysHaveValues(YamlMappingNode mapping, string prefix, List<string> errors)
    {
        foreach (var (key, value) in mapping.Children)
        {
            var name = prefix + key;
            if (value is YamlScalarNode { Style: ScalarStyle.Plain } scalar && Constants.YamlNullScalars.Contains(scalar.Value ?? string.Empty))
            {
                errors.Add($"{name} has no value.");
            }
            else if (value is YamlMappingNode nested)
            {
                CheckKeysHaveValues(nested, name + ".", errors);
            }
        }
    }

    // Returns the dotted name of the deepest key whose value contains the mark.
    private static string? KeyAt(string text, Mark mark)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(text));
        return stream.Documents.FirstOrDefault()?.RootNode is YamlMappingNode root ? KeyAt(root, string.Empty, mark) : null;
    }

    private static string? KeyAt(YamlMappingNode mapping, string prefix, Mark mark)
    {
        foreach (var (key, value) in mapping.Children)
        {
            if (!Holds(value, mark))
            {
                continue;
            }
            var name = prefix + key;
            return value is YamlMappingNode nested ? KeyAt(nested, name + ".", mark) ?? name : name;
        }
        return null;
    }

    private static bool Holds(YamlNode node, Mark mark) => node switch
    {
        YamlMappingNode mapping => mapping.Children.Any(c => Holds(c.Key, mark) || Holds(c.Value, mark)),
        YamlSequenceNode sequence => sequence.Children.Any(c => Holds(c, mark)),
        _ => node.Start.Index == mark.Index
    };

    private enum NodeShape
    {
        Value,
        List,
        Mapping
    }

    private sealed class TagMismatchException(Mark start, Mark end) : YamlException(start, end, string.Empty);

    // Throws when a core schema tag (str, int, float, bool) is on a value of another type. Other tags are left to YamlDotNet.
    private sealed class TagCheck : INodeTypeResolver
    {
        public bool Resolve(NodeEvent? nodeEvent, ref Type currentType)
        {
            if (nodeEvent is not Scalar scalar || scalar.Tag.IsEmpty || scalar.Tag.IsNonSpecific)
            {
                return false;
            }
            var underlying = Nullable.GetUnderlyingType(currentType) ?? currentType;
            var fits = underlying == typeof(object) || scalar.Tag.Value switch
            {
                Constants.YamlStrTag => underlying == typeof(string),
                Constants.YamlIntTag => underlying == typeof(int),
                Constants.YamlFloatTag => underlying == typeof(double),
                Constants.YamlBoolTag => underlying == typeof(bool),
                _ => true
            };
            if (!fits)
            {
                throw new TagMismatchException(scalar.Start, scalar.End);
            }
            return false;
        }
    }

    private sealed class ShapeCheck : INodeDeserializer
    {
        public bool Deserialize(
            IParser reader,
            Type expectedType,
            Func<IParser, Type, object?> nestedObjectDeserializer,
            out object? value,
            ObjectDeserializer rootDeserializer)
        {
            value = null;
            NodeShape? found = reader.Current switch
            {
                Scalar => NodeShape.Value,
                SequenceStart => NodeShape.List,
                MappingStart => NodeShape.Mapping,
                _ => null
            };
            var expected = ShapeOf(expectedType);
            if (found is null || expected is null || found == expected)
            {
                return false;
            }
            throw new YamlException(
                reader.Current!.Start, reader.Current.End, $"Expected {Describe(expected.Value)}, but found {Describe(found.Value)}.");
        }

        private static NodeShape? ShapeOf(Type type)
        {
            var underlying = Nullable.GetUnderlyingType(type) ?? type;
            if (underlying == typeof(object))
            {
                return null;
            }
            if (underlying == typeof(string) || underlying.IsPrimitive || underlying.IsEnum)
            {
                return NodeShape.Value;
            }
            return typeof(System.Collections.IEnumerable).IsAssignableFrom(underlying) ? NodeShape.List : NodeShape.Mapping;
        }

        private static string Describe(NodeShape shape) => shape switch
        {
            NodeShape.Value => "a single value",
            NodeShape.List => "a list",
            _ => "key: value settings"
        };
    }

    private sealed class SettingNameInspector(ITypeInspector inner) : ITypeInspector
    {
        public IEnumerable<IPropertyDescriptor> GetProperties(Type type, object? container) =>
            inner.GetProperties(type, container);

        public IPropertyDescriptor GetProperty(
            Type type, object? container, string name, bool ignoreUnmatched, bool caseInsensitivePropertyMatching)
        {
            try
            {
                return inner.GetProperty(type, container, name, ignoreUnmatched, caseInsensitivePropertyMatching);
            }
            catch (SerializationException)
            {
                throw new SerializationException($"Unknown setting '{name}'.");
            }
        }

        public string GetEnumName(Type enumType, string name) => inner.GetEnumName(enumType, name);

        public string GetEnumValue(object enumValue) => inner.GetEnumValue(enumValue);

        public bool HasParseMethod(Type type) => inner.HasParseMethod(type);

        public object? Parse(string value, Type type) => inner.Parse(value, type);
    }
}
