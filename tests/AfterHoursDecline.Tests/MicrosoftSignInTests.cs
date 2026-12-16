using System.Text;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using AfterHoursDecline.Window;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Tests;

public sealed class MicrosoftSignInTests : IDisposable
{
    internal const string ClientId = "00000000-0000-0000-0000-000000000001";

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

    internal static string TwoAccountCache() => $$"""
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

    private readonly FakeTokenStores _fakeStores = new();

    private TokenStoreFactory Stores(Func<string, string?> getEnv) =>
        TestTokenStores.Create(getEnv, protectionAvailable: true, _fakeStores);

    private MicrosoftSignIn NewSignIn(Func<string, string?> getEnv) =>
        new(NullLogger<MicrosoftSignIn>.Instance, getEnv, Stores(getEnv));

    private Func<string, string?> Env(string? clientId = ClientId, string? tenant = null) => name => name switch
    {
        "AHD_MS_CLIENT_ID" => clientId,
        "AHD_MS_TENANT" => tenant,
        "AHD_DATA_DIR" => _dataDir,
        _ => null
    };

    [Fact]
    public async Task SignIn_StillTakesRunLock()
    {
        using var held = RunLock.Acquire(_dataDir, true);
        var signIn = NewSignIn(name => name == Constants.DataDirEnv ? _dataDir : null);

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            signIn.SignInAsync(false, CancellationToken.None));

        Assert.Contains("already running", ex.Message);
        Assert.Contains("Stop the service", ex.Message);
        Assert.Empty(_fakeStores.Stores);
    }

    [Fact]
    public async Task ReadAccountId_NoCachedSignIn_ThrowsOwnerFacingError()
    {
        var signIn = NewSignIn(Env());

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(signIn.ReadAccountIdAsync);

        Assert.Contains("No cached sign-in", ex.Message);
    }

    [Fact]
    public async Task AuthProvider_OnlyGivesTokensForGraphOverHttps()
    {
        var signIn = NewSignIn(_ => null);
        var tokens = signIn.CreateTokenProvider();

        Assert.Equal(["graph.microsoft.com"], tokens.AllowedHosts);
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com.example.com/v1.0/me/events"), false, CancellationToken.None));
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("https://example.com/v1.0/me/events"), false, CancellationToken.None));
        Assert.Equal(string.Empty, await tokens.GetAuthorizationTokenAsync(new Uri("http://graph.microsoft.com/v1.0/me/events"), false, CancellationToken.None));
        await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            tokens.GetAuthorizationTokenAsync(new Uri("https://graph.microsoft.com/v1.0/me/events"), false, CancellationToken.None));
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
        var env = Env(tenant: tenant);

        var app = MicrosoftSignIn.BuildApp(env, Stores(env), NullLogger.Instance);

        Assert.Equal(expected, app.Authority);
    }

    [Fact]
    public void CheckEnvironment_MissingClientId_ListsIt()
    {
        var errors = NewSignIn(name => name == "AHD_DATA_DIR" ? _dataDir : null).CheckEnvironment();

        Assert.Contains("AHD_MS_CLIENT_ID", Assert.Single(errors));
    }

    [Fact]
    public void CheckEnvironment_MissingClientId_GivesTheTextAskedFor()
    {
        var errors = NewSignIn(Env(clientId: " ")).CheckEnvironment(BridgeConstants.SignInAppIdMissing);

        Assert.Equal(["Enter the application ID under Account, Connection, and save."], errors);
    }

    [Fact]
    public void CheckEnvironment_ClientIdSet_GivesNoAppIdText()
    {
        Assert.Empty(NewSignIn(Env()).CheckEnvironment(BridgeConstants.SignInAppIdMissing));
    }

    [Fact]
    public void CheckEnvironment_NoEncryptionKey_IsNotRequired()
    {
        Assert.Empty(NewSignIn(Env()).CheckEnvironment());
    }

    [Fact]
    public void CheckEnvironment_AddsTheStoreProblems()
    {
        var env = Env();
        var stores = TestTokenStores.Create(env, protectionAvailable: false, _fakeStores);

        var errors = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, env, stores).CheckEnvironment();

        Assert.Contains("AHD_ENCRYPTION_KEY", Assert.Single(errors));
    }

    private static readonly Uri GraphUri = new("https://graph.microsoft.com/v1.0/me/events");

    [Fact]
    public async Task TokenProvider_NoAccount_ThrowsMissing()
    {
        var tokens = NewSignIn(Env()).CreateTokenProvider();

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            tokens.GetAuthorizationTokenAsync(GraphUri, false, CancellationToken.None));

        Assert.Equal(SignInFailure.Missing, ex.SignIn);
        Assert.Equal("No cached sign-in. Run: sign-in", ex.Message);
    }

    [Fact]
    public async Task TokenProvider_SavedForOtherClientId_ThrowsMismatch()
    {
        _fakeStores.Open("tokens-owner.protected").Write(Encoding.UTF8.GetBytes(TwoAccountCache()));
        var tokens = NewSignIn(Env("00000000-0000-0000-0000-000000000002")).CreateTokenProvider();

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() =>
            tokens.GetAuthorizationTokenAsync(GraphUri, false, CancellationToken.None));

        Assert.Equal(SignInFailure.Mismatch, ex.SignIn);
        Assert.Equal("The saved sign-in was made with another app ID or tenant. Run: sign-in", ex.Message);
    }

    [Fact]
    public async Task ReadAccountId_ReadsTheProtectedStore()
    {
        _fakeStores.Open("tokens-owner.protected").Write(Encoding.UTF8.GetBytes(TwoAccountCache()));

        var id = await NewSignIn(Env()).ReadAccountIdAsync();

        Assert.EndsWith(".utid", id);
    }

    private async Task<List<IAccount>> AccountsSavedFor(string uid)
    {
        var store = _fakeStores.Open("tokens-owner.protected");
        store.Write(Encoding.UTF8.GetBytes(TwoAccountCache()));
        var first = NewSignInApp(Env());
        var kept = (await first.GetAccountsAsync()).Single(a => a.HomeAccountId.Identifier == uid + ".utid");
        await MicrosoftSignIn.RemoveOtherAccountsAsync(first, kept);
        return (await NewSignInApp(Env()).GetAccountsAsync()).ToList();
    }

    private IPublicClientApplication NewSignInApp(Func<string, string?> env) =>
        MicrosoftSignIn.BuildApp(env, Stores(env), NullLogger.Instance);

    // SignInAsync needs a real Microsoft sign-in, so this drives the same steps from the saved sign-in in the store.
    [Fact]
    public async Task SignIn_AccountChanged_DeletesFirstRunMarker()
    {
        var cachedBefore = await AccountsSavedFor("uid1");
        var marker = MarkerWithFile();

        var reset = MicrosoftSignIn.ResetFirstRunIfAccountChanged(cachedBefore, Account("uid2"), marker);

        Assert.True(reset);
        Assert.Null(marker.Read());
        Assert.False(File.Exists(Path.Combine(_dataDir, "first-run.txt")));
    }

    [Fact]
    public async Task SignIn_SameAccount_KeepsFirstRunMarker()
    {
        var cachedBefore = await AccountsSavedFor("uid1");
        var marker = MarkerWithFile();

        var reset = MicrosoftSignIn.ResetFirstRunIfAccountChanged(cachedBefore, Account("uid1"), marker);

        Assert.False(reset);
        Assert.True(File.Exists(Path.Combine(_dataDir, "first-run.txt")));
    }
}
