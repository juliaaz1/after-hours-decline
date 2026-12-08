namespace AfterHoursDecline.Tests;

public sealed class EnvironmentPathsTests
{
    [Theory]
    [InlineData(null, "./data")]
    [InlineData("", "./data")]
    [InlineData("   ", "./data")]
    [InlineData(" /srv/ahd ", "/srv/ahd")]
    public void DataDir_BlankMeansDefault(string? value, string expected)
    {
        Assert.Equal(expected, EnvironmentPaths.DataDir(name => name == "AHD_DATA_DIR" ? value : null));
    }

    [Theory]
    [InlineData(null, "./settings.yaml")]
    [InlineData("", "./settings.yaml")]
    [InlineData("   ", "./settings.yaml")]
    [InlineData(" /srv/ahd/settings.yaml ", "/srv/ahd/settings.yaml")]
    public void SettingsPath_BlankMeansDefault(string? value, string expected)
    {
        Assert.Equal(expected, EnvironmentPaths.SettingsPath(name => name == "AHD_SETTINGS" ? value : null));
    }
}
