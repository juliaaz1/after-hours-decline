using AfterHoursDecline.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;

namespace AfterHoursDecline.Tests;

public sealed class MicrosoftSignInTests
{
    [Fact]
    public async Task AuthProvider_OnlyGivesTokensForGraphOverHttps()
    {
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, _ => null);
        var provider = Assert.IsType<BaseBearerTokenAuthenticationProvider>(signIn.CreateAuthProvider());
        var tokens = provider.AccessTokenProvider;

        Assert.Equal(["graph.microsoft.com"], tokens.AllowedHostsValidator.AllowedHosts);
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("https://example.com/v1.0/me/events")));
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("http://graph.microsoft.com/v1.0/me/events")));
        await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            tokens.GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com/v1.0/me/events")));
    }

    [Theory]
    [InlineData(null, "organizations")]
    [InlineData("", "organizations")]
    [InlineData("   ", "organizations")]
    [InlineData("consumers", "consumers")]
    [InlineData(" sample-tenant-id ", "sample-tenant-id")]
    public void ResolveTenant_BlankMeansDefault(string? tenant, string expected)
    {
        Assert.Equal(expected, MicrosoftSignIn.ResolveTenant(name => name == "AHD_MS_TENANT" ? tenant : null));
    }

    [Fact]
    public void Scopes_AreCalendarsReadWriteAndMailboxSettingsRead()
    {
        Assert.Equal(["Calendars.ReadWrite", "MailboxSettings.Read"], MicrosoftSignIn.Scopes);
    }

    [Theory]
    [InlineData(null, "https://login.microsoftonline.com/organizations/")]
    [InlineData(" sample-tenant-id ", "https://login.microsoftonline.com/sample-tenant-id/")]
    public void BuildApp_AuthorityUsesResolvedTenant(string? tenant, string expected)
    {
        var key = Convert.ToBase64String(new byte[32]);
        var dataDir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

        var app = MicrosoftSignIn.BuildApp(name => name switch
        {
            "AHD_MS_CLIENT_ID" => "00000000-0000-0000-0000-000000000001",
            "AHD_ENCRYPTION_KEY" => key,
            "AHD_MS_TENANT" => tenant,
            "AHD_DATA_DIR" => dataDir,
            _ => null
        }, NullLogger.Instance);

        Assert.Equal(expected, app.Authority);
    }

    [Fact]
    public void CheckEnvironment_MissingValues_ListsBoth()
    {
        var errors = MicrosoftSignIn.CheckEnvironment(_ => null);

        Assert.Equal(2, errors.Count);
        Assert.Contains("AHD_MS_CLIENT_ID", errors[0]);
        Assert.Contains("AHD_ENCRYPTION_KEY", errors[1]);
    }

    [Fact]
    public void CheckEnvironment_ValidValues_ReturnsNoErrors()
    {
        var key = Convert.ToBase64String(new byte[32]);

        var errors = MicrosoftSignIn.CheckEnvironment(name => name switch
        {
            "AHD_MS_CLIENT_ID" => "sample-client-id",
            "AHD_ENCRYPTION_KEY" => key,
            _ => null
        });

        Assert.Empty(errors);
    }
}
