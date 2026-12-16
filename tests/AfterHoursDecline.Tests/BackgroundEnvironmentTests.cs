using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tests;

public sealed class BackgroundEnvironmentTests
{
    [Fact]
    public void Needed_TakesAhdVariables_LeavesOthersAndBadNames()
    {
        var needed = BackgroundEnvironment.Needed(["AHD_MS_CLIENT_ID", "ahd_lower", "PATH", "HOME", "AHD_BAD NAME", "AHD_A=B", "AHD_MS_CLIENT_ID"]);

        Assert.Equal(["AHD_MS_CLIENT_ID", "ahd_lower"], needed);
    }

    [Fact]
    public void ForEntry_GivesSetValuesAndFullPaths_LeavesBlankOnesOut()
    {
        var env = new Dictionary<string, string>
        {
            ["AHD_MS_CLIENT_ID"] = "id", ["AHD_EMPTY"] = "", ["AHD_BLANK"] = "  ", ["OTHER"] = "x"
        };
        var settingsFile = Path.Combine(Path.GetTempPath(), "a", "..", "settings.yaml");
        var dataFolder = Path.Combine(Path.GetTempPath(), "data");

        var values = BackgroundEnvironment.ForEntry(env.GetValueOrDefault, env.Keys, settingsFile, dataFolder);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["AHD_DATA_DIR"] = dataFolder,
                ["AHD_MS_CLIENT_ID"] = "id",
                ["AHD_SETTINGS"] = Path.GetFullPath(settingsFile)
            },
            values);
    }

    [Fact]
    public void OnlyInProcess_GivesVariablesTheServiceLacks_LeavesThePathVariables()
    {
        var process = new Dictionary<string, string>
        {
            ["AHD_MS_CLIENT_ID"] = "id",
            ["AHD_MS_TENANT"] = "tenant",
            ["AHD_SETTINGS"] = "elsewhere.yaml",
            ["AHD_BLANK"] = " "
        };
        var service = new Dictionary<string, string> { ["AHD_MS_TENANT"] = "tenant" };

        var onlyHere = BackgroundEnvironment.OnlyInProcess(process.GetValueOrDefault, process.Keys, service.GetValueOrDefault);

        Assert.Equal(["AHD_MS_CLIENT_ID"], onlyHere);
    }
}
