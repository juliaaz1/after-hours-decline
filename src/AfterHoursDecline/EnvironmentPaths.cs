namespace AfterHoursDecline;

public static class EnvironmentPaths
{
    public static string DataDir(Func<string, string?> getEnv) =>
        ValueOrDefault(getEnv(Constants.DataDirEnv), Constants.DefaultDataDir);

    public static string SettingsPath(Func<string, string?> getEnv) =>
        ValueOrDefault(getEnv(Constants.SettingsPathEnv), Constants.DefaultSettingsPath);

    private static string ValueOrDefault(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
