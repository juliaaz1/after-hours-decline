using AfterHoursDecline.Settings;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class SettingsLoaderTests
{
    private const string FakeClientId = "11111111-1111-1111-1111-111111111111";
    private const string FakeTenant = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public void Connection_IsRead()
    {
        var settings = LoadText($"""
            connection:
              microsoftClientId: {FakeClientId}
              microsoftTenant: {FakeTenant}
            """);

        Assert.Equal(FakeClientId, settings.Connection?.MicrosoftClientId);
        Assert.Equal(FakeTenant, settings.Connection?.MicrosoftTenant);
    }

    [Fact]
    public void Connection_Absent_IsNull()
    {
        Assert.Null(LoadText("").Connection);
    }

    [Fact]
    public void Connection_UnknownKey_IsAnError()
    {
        Assert.Contains("Unknown setting 'microsoftClient'", ErrorFor("""
            connection:
              microsoftClient: x
            """));
    }

    [Fact]
    public void Connection_BlankValues_CountAsUnset()
    {
        var settings = LoadText("""
            connection:
              microsoftClientId: "   "
              microsoftTenant: ""
            """);

        Assert.Null(settings.Connection?.MicrosoftClientId);
        Assert.Null(settings.Connection?.MicrosoftTenant);
    }

    [Fact]
    public void ExampleFile_StillLoads()
    {
        Assert.Null(SettingsLoader.Load(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml")).Connection);
    }

    [Fact]
    public void Load_MissingFile_IsAReadFailure()
    {
        var ex = Assert.Throws<SettingsException>(() => SettingsLoader.Load(Path.Combine(Path.GetTempPath(), "ahd-missing-" + Guid.NewGuid().ToString("N") + ".yaml")));

        Assert.True(ex.ReadFailed);
        Assert.StartsWith("Cannot read settings file ", Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_FileHeldWithoutSharing_IsAReadFailure()
    {
        var path = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N") + ".yaml");
        File.WriteAllText(path, "pollMinutes: 5\n");
        try
        {
            using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var ex = Assert.Throws<SettingsException>(() => SettingsLoader.Load(path));

            Assert.True(ex.ReadFailed);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Unavailable_IsRead()
    {
        var settings = LoadText("""
            unavailable:
              - days: [Mon, tue]
                start: "12:00"
                end: "13:00"
              - days: [fri]
                start: "15:00"
                end: "24:00"
              - days: [sat]
                start: "18:00"
                end: "00:00"
            """);
        Assert.Equal(3, settings.Unavailable.Count);
        Assert.Equal(new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday }, settings.Unavailable[0].Days);
        Assert.Equal(new LocalTime(12, 0), settings.Unavailable[0].Start);
        Assert.Equal(new LocalTime(13, 0), settings.Unavailable[0].End);
        Assert.Null(settings.Unavailable[1].End);
        Assert.Null(settings.Unavailable[2].End);
    }

    [Fact]
    public void Unavailable_Absent_IsEmpty() => Assert.Empty(LoadText("").Unavailable);

    [Theory]
    [InlineData("- days: []\n  start: \"09:00\"\n  end: \"10:00\"", "unavailable[0].days has no days.")]
    [InlineData("- days: [funday]\n  start: \"09:00\"\n  end: \"10:00\"", "unavailable[0].days entry 'funday' is not a day. Use mon, tue, wed, thu, fri, sat or sun.")]
    [InlineData("- days: [mon]\n  end: \"10:00\"", "unavailable[0].start is missing.")]
    [InlineData("- days: [mon]\n  start: \"9am\"\n  end: \"10:00\"", "unavailable[0].start '9am' is not a time like 09:00.")]
    [InlineData("- days: [mon]\n  start: \"24:00\"\n  end: \"10:00\"", "unavailable[0].start '24:00' is not a time like 09:00.")]
    [InlineData("- days: [mon]\n  start: \"10:00\"\n  end: \"9am\"", "unavailable[0].end '9am' is not a time like 09:00.")]
    [InlineData("- days: [mon]\n  start: \"10:00\"", "unavailable[0].end is missing.")]
    [InlineData("- days: [mon]\n  start: \"10:00\"\n  end: \"10:00\"", "unavailable[0].end must be later than start.")]
    [InlineData("- days: [mon]\n  start: \"10:00\"\n  end: \"09:00\"", "unavailable[0].end must be later than start.")]
    public void Unavailable_BadEntry_NamesTheField(string list, string error)
    {
        Assert.Contains(error, ErrorFor("unavailable:\n" + Indent(list)));
    }

    [Fact]
    public void Unavailable_NullItem_NamesTheItem()
    {
        Assert.Contains("unavailable[0] has no value.", ErrorFor("unavailable:\n  -\n"));
    }

    private static string Indent(string text) => string.Join("\n", text.Split('\n').Select(line => "  " + line));

    private static DeclineSettings LoadText(string yaml)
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

    private static string ErrorFor(string yaml) =>
        Assert.Throws<SettingsException>(() => LoadText(yaml)).Message;

    [Fact]
    public void Load_ExampleFile_ParsesEveryValue()
    {
        var settings = SettingsLoader.Load(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml"));

        Assert.Equal(60, settings.HorizonDays);
        Assert.Equal(5, settings.PollMinutes);
        Assert.Equal(ResponseAction.Decline, settings.Action);
        Assert.Equal(PartlyOutsidePolicy.Ignore, settings.PartlyOutside);
        Assert.StartsWith("Thanks for the invite.", settings.Message);
        Assert.False(settings.HandleExistingInvites);
        Assert.Equal(20, settings.MaxResponsesPerRun);
        Assert.Empty(settings.Allow.Organizers);
        Assert.Empty(settings.Allow.Domains);
        Assert.Empty(settings.Allow.TitleContains);
    }

    [Fact]
    public void Load_EmptyFile_UsesDefaults()
    {
        var settings = LoadText("");

        Assert.Equal(60, settings.HorizonDays);
        Assert.Equal(5, settings.PollMinutes);
        Assert.Equal(ResponseAction.Decline, settings.Action);
        Assert.Equal(PartlyOutsidePolicy.Ignore, settings.PartlyOutside);
        Assert.Null(settings.Message);
        Assert.False(settings.HandleExistingInvites);
        Assert.Equal(20, settings.MaxResponsesPerRun);
        Assert.Empty(settings.Allow.Domains);
    }

    [Fact]
    public void Load_EnumNamesAreCaseInsensitive()
    {
        var settings = LoadText("""
            action: TENTATIVE
            partlyOutside: Decline
            """);

        Assert.Equal(ResponseAction.Tentative, settings.Action);
        Assert.Equal(PartlyOutsidePolicy.Decline, settings.PartlyOutside);
    }

    [Fact]
    public void Load_AllowLists_AreRead()
    {
        var settings = LoadText("""
            allow:
              organizers: [boss@example.com]
              domains: [example.com]
              titleContains: [Standup]
            """);

        Assert.Equal(["boss@example.com"], settings.Allow.Organizers);
        Assert.Equal(["example.com"], settings.Allow.Domains);
        Assert.Equal(["Standup"], settings.Allow.TitleContains);
    }

    [Theory]
    [InlineData("horizonDays: 0", "horizonDays")]
    [InlineData("horizonDays: 366", "horizonDays")]
    [InlineData("pollMinutes: 0", "pollMinutes")]
    [InlineData("pollMinutes: 61", "pollMinutes")]
    [InlineData("maxResponsesPerRun: 0", "maxResponsesPerRun")]
    [InlineData("maxResponsesPerRun: 501", "maxResponsesPerRun")]
    [InlineData("action: ignore", "action")]
    [InlineData("partlyOutside: maybe", "partlyOutside")]
    [InlineData("allow:\n  domains: [\"@example.com\"]", "allow.domains")]
    [InlineData("allow:\n  domains: [\"a@example.com\"]", "allow.domains")]
    public void Load_BadValue_NamesTheKey(string yaml, string key)
    {
        Assert.Contains(key, ErrorFor(yaml));
    }

    [Fact]
    public void Load_BoundaryValues_Pass()
    {
        var settings = LoadText("""
            horizonDays: 365
            pollMinutes: 60
            maxResponsesPerRun: 500
            """);

        Assert.Equal(365, settings.HorizonDays);
        Assert.Equal(60, settings.PollMinutes);
        Assert.Equal(500, settings.MaxResponsesPerRun);
    }

    [Fact]
    public void Load_MessageOver1000Chars_Fails()
    {
        Assert.Contains("message", ErrorFor("message: \"" + new string('a', 1001) + "\""));
        Assert.Equal(1000, LoadText("message: \"" + new string('a', 1000) + "\"").Message!.Length);
    }

    [Fact]
    public void Load_ListsEveryError()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            horizonDays: 0
            action: nope
            """));

        Assert.Equal(2, ex.Errors.Count);
    }

    [Fact]
    public void Load_MissingFile_Throws()
    {
        Assert.Throws<SettingsException>(() => SettingsLoader.Load(Path.Combine(Path.GetTempPath(), "ahd-missing.yaml")));
    }

    [Fact]
    public void Load_BadYaml_Throws()
    {
        Assert.Throws<SettingsException>(() => LoadText("horizonDays: [1, 2"));
    }

    [Theory]
    [InlineData("horizonDays: abc", "line 1, column 14")]
    [InlineData("horizonDays: 99999999999", "line 1, column 14")]
    [InlineData("pollMinutes: 5\nhorizonDays: [5]", "line 2, column 14")]
    [InlineData("allow:\n  domains: example.com", "line 2, column 12")]
    [InlineData("- horizonDays: 5", "line 1, column 1")]
    [InlineData("horizonDays: a: b", "line 1, column 15")]
    public void Load_ParseError_GivesLocationAndReason(string yaml, string location)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        var error = Assert.Single(ex.Errors);
        Assert.StartsWith("Cannot parse ", error);
        Assert.Contains($" at {location}: ", error);
        Assert.DoesNotContain("Exception during deserialization", error);
        Assert.DoesNotContain("SettingsDto", error);
        Assert.DoesNotContain("AllowDto", error);
        Assert.DoesNotContain("(Line:", error);
    }

    [Theory]
    [InlineData("allow:\n  domains: example.com", "Expected a list, but found a single value.")]
    [InlineData("horizonDays: [5]", "Expected a single value, but found a list.")]
    [InlineData("- horizonDays: 5", "Expected key: value settings, but found a list.")]
    public void Load_WrongShape_SaysWhatWasExpected(string yaml, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.EndsWith($": {expected}", Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("horizonDays: !!str 5", "line 1, column 14", "horizonDays")]
    [InlineData("pollMinutes: !!float 5", "line 1, column 14", "pollMinutes")]
    [InlineData("handleExistingInvites: !!str true", "line 1, column 24", "handleExistingInvites")]
    [InlineData("message: !!int 5", "line 1, column 10", "message")]
    [InlineData("pollMinutes: 5\nmaxResponsesPerRun: !!str 5", "line 2, column 21", "maxResponsesPerRun")]
    [InlineData("allow:\n  domains: [!!int 5]", "line 2, column 13", "allow.domains")]
    public void Load_TagThatDoesNotMatchTheType_NamesTheKey(string yaml, string location, string key)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.EndsWith(
            $" at {location}: {key} has a YAML tag that doesn't match its type. Remove the tag.",
            Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("horizonDays: !!int 5", 5)]
    [InlineData("horizonDays: !!int '7'", 7)]
    public void Load_TagThatMatchesTheType_IsRead(string yaml, int expected)
    {
        Assert.Equal(expected, LoadText(yaml).HorizonDays);
    }

    [Theory]
    [InlineData("horizonDay: 5", "line 1, column 1: Unknown setting 'horizonDay'.")]
    [InlineData("allow:\n  domain: [example.com]", "line 2, column 3: Unknown setting 'domain'.")]
    public void Load_UnknownKey_NamesTheKey(string yaml, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.EndsWith($" at {expected}", Assert.Single(ex.Errors));
    }

    [Theory]
    [InlineData("horizonDays: 5\nhorizonDays: 6", "line 2, column 1", "horizonDays")]
    [InlineData("allow:\n  domains: [a.com]\n  domains: [b.com]", "line 3, column 3", "domains")]
    public void Load_DuplicateKey_Fails(string yaml, string location, string key)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        var error = Assert.Single(ex.Errors);
        Assert.Contains($" at {location}: ", error);
        Assert.Contains(key, error);
    }

    [Theory]
    [InlineData("horizonDays:", "horizonDays has no value.")]
    [InlineData("pollMinutes: ~", "pollMinutes has no value.")]
    [InlineData("action: null", "action has no value.")]
    [InlineData("message:", "message has no value.")]
    [InlineData("handleExistingInvites:", "handleExistingInvites has no value.")]
    [InlineData("allow:", "allow has no value.")]
    [InlineData("allow:\n  domains:", "allow.domains has no value.")]
    public void Load_KeyWithoutValue_Fails(string yaml, string expected)
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText(yaml));

        Assert.Equal(expected, Assert.Single(ex.Errors));
    }

    [Fact]
    public void Load_EmptyQuotedMessage_MeansNoMessage()
    {
        Assert.Null(LoadText("message: \"\"").Message);
    }

    [Fact]
    public void SettingsLoader_ErrorsUseSettingNames()
    {
        var ex = Assert.Throws<SettingsException>(() => LoadText("""
            horizonDays: 0
            pollMinutes: 0
            maxResponsesPerRun: 0
            action: nope
            partlyOutside: nope
            allow:
              organizers: [""]
              domains: ["a@example.com"]
              titleContains: [""]
            """));

        Assert.Equal(
            [
                $"{SettingNames.HorizonDays} is 0 but must be between 1 and 365.",
                $"{SettingNames.PollMinutes} is 0 but must be between 1 and 60.",
                $"{SettingNames.MaxResponsesPerRun} is 0 but must be between 1 and 500.",
                $"{SettingNames.Action} 'nope' is not one of: Decline, Tentative.",
                $"{SettingNames.PartlyOutside} 'nope' is not one of: Ignore, Tentative, Decline.",
                $"{SettingNames.Field(SettingNames.Allow, SettingNames.Organizers)} has an empty entry.",
                $"{SettingNames.Field(SettingNames.Allow, SettingNames.TitleContains)} has an empty entry.",
                $"{SettingNames.Field(SettingNames.Allow, SettingNames.Domains)} entry 'a@example.com' must be a domain without '@'. "
                + $"Put email addresses in {SettingNames.Field(SettingNames.Allow, SettingNames.Organizers)}."
            ],
            ex.Errors);
        Assert.Equal("allow.organizers", SettingNames.Field(SettingNames.Allow, SettingNames.Organizers));
        Assert.Equal("allow[2]", SettingNames.Item(SettingNames.Allow, 2));
        Assert.Equal("handleExistingInvites", SettingNames.HandleExistingInvites);
        Assert.Equal("message", SettingNames.Message);
    }
}
