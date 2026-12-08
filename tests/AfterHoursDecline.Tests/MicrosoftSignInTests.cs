using System.Text;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Running;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;
using Microsoft.Kiota.Abstractions.Authentication;

namespace AfterHoursDecline.Tests;

public sealed class MicrosoftSignInTests : IDisposable
{
    private const string ClientId = "00000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task RemoveOtherAccounts_KeepsOnlyTheSignedInAccount()
    {
        var app = PublicClientApplicationBuilder.Create(ClientId).Build();
        var cache = Encoding.UTF8.GetBytes(TwoAccountCache());
        app.UserTokenCache.SetBeforeAccess(args =>
        {
            if (cache is not null)
            {
                args.TokenCache.DeserializeMsalV3(cache);
                cache = null;
            }
        });
        var accounts = (await app.GetAccountsAsync()).ToList();
        Assert.Equal(2, accounts.Count);
        var kept = accounts.Single(a => a.Username == "second@example.com");

        await MicrosoftSignIn.RemoveOtherAccountsAsync(app, kept);

        var left = Assert.Single(await app.GetAccountsAsync());
        Assert.Equal(kept.HomeAccountId.Identifier, left.HomeAccountId.Identifier);
    }

    private sealed record TestAccount(string Username, string Environment, AccountId HomeAccountId) : IAccount;

    private static IAccount Account(string uid) =>
        new TestAccount($"{uid}@example.com", "login.microsoftonline.com", new AccountId($"{uid}.utid", uid, "utid"));

    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "ahd-signin-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, true);
        }
    }

    private FirstRunMarker MarkerWithFile()
    {
        Directory.CreateDirectory(_dataDir);
        File.WriteAllText(Path.Combine(_dataDir, "first-run.txt"), "2026-11-01T08:00:00Z");
        return new FirstRunMarker(_dataDir);
    }

    public static TheoryData<string[], bool> CachedBefore => new()
    {
        { ["uid1"], true },
        { ["uid2", "uid1"], true },
        { [], true },
        { ["uid2"], false },
        { ["uid2", "uid2"], false }
    };

    [Theory]
    [MemberData(nameof(CachedBefore))]
    public void ResetFirstRunIfAccountChanged_DeletesTheMarkerUnlessOnlyTheSameAccountWasCached(string[] cached, bool reset)
    {
        var marker = MarkerWithFile();

        var result = MicrosoftSignIn.ResetFirstRunIfAccountChanged(cached.Select(Account), Account("uid2"), marker);

        Assert.Equal(reset, result);
        Assert.Equal(reset, marker.Read() is null);
    }

    [Fact]
    public void ResetFirstRunIfAccountChanged_NoMarker_ReturnsFalse()
    {
        var marker = new FirstRunMarker(_dataDir);

        Assert.False(MicrosoftSignIn.ResetFirstRunIfAccountChanged([Account("uid1")], Account("uid2"), marker));
    }

    private static string TwoAccountCache() => $$"""
        {
          "Account": {
            {{AccountEntry("uid1", "first@example.com")}},
            {{AccountEntry("uid2", "second@example.com")}}
          },
          "RefreshToken": {
            {{RefreshTokenEntry("uid1")}},
            {{RefreshTokenEntry("uid2")}}
          },
          "AccessToken": {},
          "IdToken": {},
          "AppMetadata": {}
        }
        """;

    private static string AccountEntry(string uid, string username) => $$"""
        "{{uid}}.utid-login.microsoftonline.com-utid": {
          "home_account_id": "{{uid}}.utid",
          "environment": "login.microsoftonline.com",
          "realm": "utid",
          "local_account_id": "{{uid}}",
          "username": "{{username}}",
          "authority_type": "MSSTS"
        }
        """;

    private static string RefreshTokenEntry(string uid) => $$"""
        "{{uid}}.utid-login.microsoftonline.com-refreshtoken-{{ClientId}}--": {
          "home_account_id": "{{uid}}.utid",
          "environment": "login.microsoftonline.com",
          "client_id": "{{ClientId}}",
          "credential_type": "RefreshToken",
          "secret": "sample-refresh-token"
        }
        """;

    [Fact]
    public async Task SignIn_WhileARunHoldsTheLock_FailsBeforeSigningIn()
    {
        using var held = RunLock.Acquire(_dataDir);
        var signIn = new MicrosoftSignIn(
            NullLogger<MicrosoftSignIn>.Instance, name => name == Constants.DataDirEnv ? _dataDir : null);

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            signIn.SignInAsync(false, CancellationToken.None));

        Assert.Contains("already running", ex.Message);
        Assert.Contains("Stop the service", ex.Message);
        Assert.False(File.Exists(Path.Combine(_dataDir, "tokens-owner.bin")));
    }

    [Fact]
    public async Task ReadAccountId_NoCachedSignIn_ThrowsOwnerFacingError()
    {
        var key = Convert.ToBase64String(new byte[32]);
        var signIn = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, name => name switch
        {
            "AHD_MS_CLIENT_ID" => ClientId,
            "AHD_ENCRYPTION_KEY" => key,
            "AHD_DATA_DIR" => _dataDir,
            _ => null
        });

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(signIn.ReadAccountIdAsync);

        Assert.Contains("No cached sign-in", ex.Message);
    }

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
            "AHD_MS_CLIENT_ID" => ClientId,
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
