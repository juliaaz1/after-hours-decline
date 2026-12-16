namespace AfterHoursDecline.Settings;

public static class EffectiveEnvironment
{
    public static Func<string, string?> Create(Func<string, string?> processEnv, ConnectionSettings? connection) =>
        name =>
        {
            var value = processEnv(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
            var fallback = connection is null ? null : name switch
            {
                Constants.MsClientIdEnv => connection.MicrosoftClientId,
                Constants.MsTenantEnv => connection.MicrosoftTenant,
                _ => null
            };
            return string.IsNullOrWhiteSpace(fallback) ? value : fallback;
        };
}
