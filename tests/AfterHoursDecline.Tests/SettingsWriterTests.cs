using System.Text.Json;
using NodaTime;
using AfterHoursDecline.Settings;

namespace AfterHoursDecline.Tests;

public sealed class SettingsWriterTests
{
    private const string Header = "# Written by the after-hours decline settings window.";

    [Fact]
    public void ExampleFile_RoundTrips()
    {
        var path = ExamplePath();
        var expected = SettingsLoader.Load(path);

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(File.ReadAllText(path)));

        AssertSameSettings(expected, LoadText(yaml));
    }

    [Fact]
    public void ExampleFileUncommented_RoundTrips()
    {
        var text = UncommentedExample();
        var expected = LoadText(text);

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(text));

        Assert.NotNull(expected.Connection);
        AssertSameSettings(expected, LoadText(yaml));
    }

    [Fact]
    public void Unavailable_RoundTrips()
    {
        var doc = new SettingsDocument
        {
            Unavailable =
            [
                new UnavailableDto { Days = ["mon", "tue"], Start = "12:00", End = "13:00" },
                new UnavailableDto { Days = ["fri"], Start = "15:00", End = "24:00" },
                new UnavailableDto { Days = ["sat"], Start = "18:00", End = "00:00" }
            ]
        };

        var yaml = SettingsWriter.ToYaml(doc);
        var loaded = LoadText(yaml);

        Assert.Contains("days: [mon, tue]", yaml);
        Assert.Contains("start: \"12:00\"", yaml);
        Assert.Equal(3, loaded.Unavailable.Count);
        Assert.Equal(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday }, loaded.Unavailable[0].Days);
        Assert.Equal(new LocalTime(12, 0), loaded.Unavailable[0].Start);
        Assert.Equal(new LocalTime(13, 0), loaded.Unavailable[0].End);
        Assert.Null(loaded.Unavailable[1].End);
        Assert.Null(loaded.Unavailable[2].End);
    }

    [Fact]
    public void ToYaml_StartsWithHeader_AndFollowsExampleKeyOrder()
    {
        var text = UncommentedExample();

        var yaml = SettingsWriter.ToYaml(SettingsLoader.ReadDto(text));

        Assert.StartsWith(Header + "\n", yaml);
        Assert.Equal(TopLevelKeys(text), TopLevelKeys(yaml));
    }

    [Fact]
    public void ToYaml_OmitsNulls()
    {
        var yaml = SettingsWriter.ToYaml(new SettingsDocument { HorizonDays = 30 });

        Assert.Equal(Header + "\nhorizonDays: 30\n", yaml);
    }

    // A message of exactly the longest length the loader accepts.
    private static string LongMessage()
    {
        const string start = "Thanks: \"yes\" # no\n  Zoë café ";
        var message = start + new string('x', Constants.MaxMessageChars - start.Length);
        Assert.Equal(Constants.MaxMessageChars, message.Length);
        return message;
    }

    public static TheoryData<string> TrickyMessages() =>
    [
        "Prep: 1:1",
        "\"quoted\"",
        "# not a comment",
        " leading space",
        "Zoë café",
        "line\nbreak",
        "yes",
        "null",
        "012",
        "trailing space ",
        "- dash",
        "[list]",
        "{map}",
        "&anchor",
        "*alias",
        "!tag",
        "%percent",
        "@at",
        "'single'",
        "back\\slash",
        "tab\there",
        "a #b",
        "key:",
        LongMessage()
    ];

    [Theory]
    [MemberData(nameof(TrickyMessages))]
    public void TrickyText_RoundTrips(string message)
    {
        var doc = new SettingsDocument
        {
            Message = message,
            Allow = new AllowDto { Organizers = ["yes", "null", "012"], Domains = ["no", "~"], TitleContains = ["on", "1e3"] },
            Connection = new ConnectionDto { MicrosoftTenant = message }
        };

        var yaml = SettingsWriter.ToYaml(doc);
        var settings = LoadText(yaml);
        var read = SettingsLoader.ReadDto(yaml);

        Assert.Equal(message, settings.Message);
        Assert.Equal(["yes", "null", "012"], settings.Allow.Organizers);
        Assert.Equal(["no", "~"], settings.Allow.Domains);
        Assert.Equal(["on", "1e3"], settings.Allow.TitleContains);
        Assert.Equal(message.Trim(), settings.Connection?.MicrosoftTenant);
        Assert.Equal(message, read.Connection?.MicrosoftTenant);
        Assert.Equal(yaml, SettingsWriter.ToYaml(read));
    }

    [Fact]
    public void ToYaml_WritesEmptyLists_AsOneLine()
    {
        var yaml = SettingsWriter.ToYaml(new SettingsDocument { Allow = new AllowDto { Organizers = [], Domains = ["example.com"] } });

        Assert.Equal(Header + "\nallow:\n  organizers: []\n  domains: [example.com]\n", yaml);
    }

    [Fact]
    public void Json_RoundTrips_WithYamlKeyNames()
    {
        var doc = SettingsLoader.ReadDto(UncommentedExample());

        var json = JsonSerializer.Serialize(doc, SettingsJsonContext.Default.SettingsDocument);
        var back = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.SettingsDocument);

        Assert.Contains("\"horizonDays\":", json);
        Assert.Contains("\"handleExistingInvites\":", json);
        Assert.Contains("\"titleContains\":", json);
        Assert.Contains("\"microsoftClientId\":", json);
        Assert.DoesNotContain(":null", json);
        Assert.Equal(SettingsWriter.ToYaml(doc), SettingsWriter.ToYaml(back!));
    }

    [Fact]
    public void Json_UnknownKeys_NeverReachTheFile()
    {
        const string json = """{"horizonDays":30,"secret":"s3cret","connection":{"secret":"s3cret","microsoftTenant":"t"}}""";

        var doc = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.SettingsDocument)!;
        var yaml = SettingsWriter.ToYaml(doc);

        Assert.DoesNotContain("s3cret", yaml);
        Assert.Equal(Header + "\nhorizonDays: 30\nconnection:\n  microsoftTenant: t\n", yaml);
    }

    internal static string ExamplePath() => Path.Combine(AppContext.BaseDirectory, "settings.example.yaml");

    // Uncomments the example's optional connection section.
    internal static string UncommentedExample()
    {
        var lines = File.ReadAllLines(ExamplePath()).ToList();
        foreach (var first in new[] { "# unavailable:", "# connection:" })
        {
            for (var i = lines.IndexOf(first); i < lines.Count && lines[i].StartsWith('#'); i++)
            {
                lines[i] = lines[i][2..];
            }
        }
        return string.Join("\n", lines);
    }

    internal static DeclineSettings LoadText(string yaml)
    {
        var path = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, yaml);
        try
        {
            return SettingsLoader.Load(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static List<string> TopLevelKeys(string yaml) =>
        yaml.Split('\n')
            .Where(l => l.Length > 0 && char.IsLetter(l[0]))
            .Select(l => l[..l.IndexOf(':')])
            .ToList();

    internal static void AssertSameSettings(DeclineSettings expected, DeclineSettings actual)
    {
        var compared = new[]
        {
            nameof(DeclineSettings.HorizonDays), nameof(DeclineSettings.PollMinutes), nameof(DeclineSettings.Action),
            nameof(DeclineSettings.PartlyOutside), nameof(DeclineSettings.Message), nameof(DeclineSettings.HandleExistingInvites),
            nameof(DeclineSettings.MaxResponsesPerRun), nameof(DeclineSettings.Allow), nameof(DeclineSettings.Connection), nameof(DeclineSettings.Unavailable)
        };
        Assert.Equal(
            typeof(DeclineSettings).GetProperties().Select(p => p.Name).Order(),
            compared.Order());

        Assert.Equal(expected.HorizonDays, actual.HorizonDays);
        Assert.Equal(expected.PollMinutes, actual.PollMinutes);
        Assert.Equal(expected.Action, actual.Action);
        Assert.Equal(expected.PartlyOutside, actual.PartlyOutside);
        Assert.Equal(expected.Message, actual.Message);
        Assert.Equal(expected.HandleExistingInvites, actual.HandleExistingInvites);
        Assert.Equal(expected.MaxResponsesPerRun, actual.MaxResponsesPerRun);
        Assert.Equal(expected.Allow.Organizers, actual.Allow.Organizers);
        Assert.Equal(expected.Allow.Domains, actual.Allow.Domains);
        Assert.Equal(expected.Allow.TitleContains, actual.Allow.TitleContains);
        Assert.Equal(expected.Connection, actual.Connection);
        Assert.Equal(expected.Unavailable.Count, actual.Unavailable.Count);
        for (var i = 0; i < expected.Unavailable.Count; i++)
        {
            Assert.Equal(expected.Unavailable[i].Days.Order(), actual.Unavailable[i].Days.Order());
            Assert.Equal(expected.Unavailable[i].Start, actual.Unavailable[i].Start);
            Assert.Equal(expected.Unavailable[i].End, actual.Unavailable[i].End);
        }
    }
}
