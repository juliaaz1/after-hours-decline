using AfterHoursDecline.Settings;

namespace AfterHoursDecline.Tests;

public sealed class SettingsLoaderTests
{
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
}
