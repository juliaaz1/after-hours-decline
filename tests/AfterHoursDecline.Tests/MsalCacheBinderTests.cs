using System.Security.Cryptography;
using AfterHoursDecline.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Tests;

public sealed class MsalCacheBinderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public async Task BeforeAccess_FileWrittenWithOtherKey_TreatsCacheAsEmpty()
    {
        var path = Path.Combine(_dir, "tokens-test.bin");
        new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)).Write([1, 2, 3]);
        var app = PublicClientApplicationBuilder.Create(Guid.NewGuid().ToString()).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)), NullLogger.Instance);

        var accounts = await app.GetAccountsAsync();

        Assert.Empty(accounts);
    }

    [Fact]
    public async Task BeforeAccess_FileWrittenWithOtherKey_LogsFileNameWithoutFolder()
    {
        var path = Path.Combine(_dir, "tokens-test.bin");
        new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)).Write([1, 2, 3]);
        var app = PublicClientApplicationBuilder.Create(Guid.NewGuid().ToString()).Build();
        var logger = new CapturingLogger<MsalCacheBinderTests>();
        MsalCacheBinder.Bind(app.UserTokenCache, new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32)), logger);

        await app.GetAccountsAsync();

        var text = logger.AllText();
        Assert.Contains("tokens-test.bin", text);
        Assert.DoesNotContain(_dir, text);
    }

    [Fact]
    public async Task Bind_NoSavedCache_ClearsAccountsInMemory()
    {
        var path = Path.Combine(_dir, "tokens-test.bin");
        var store = new EncryptedFileStore(path, RandomNumberGenerator.GetBytes(32));
        store.Write(System.Text.Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()));
        var app = PublicClientApplicationBuilder.Create(MicrosoftSignInTests.ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal(2, (await app.GetAccountsAsync()).Count());

        File.Delete(path);

        Assert.Empty(await app.GetAccountsAsync());
    }

    [Fact]
    public async Task BeforeAccess_ProtectedStoreCantBeRead_TreatsCacheAsEmptyAndWarnsWithFileName()
    {
        var keychain = new FakeKeychainStorage { ReadFailure = new InvalidOperationException("Sample keychain failure.") };
        var store = new ProtectedTokenStore(_dir, "tokens-test.protected", keychain);
        var logger = new CapturingLogger<MsalCacheBinderTests>();
        var app = PublicClientApplicationBuilder.Create(MicrosoftSignInTests.ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, logger);

        Assert.Empty(await app.GetAccountsAsync());

        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("tokens-test.protected", warning);
        Assert.DoesNotContain(_dir, warning);
        Assert.Contains("sign-in", warning);
    }

    [Fact]
    public async Task Cache_ReadsFromAndWritesChangesToTheStore()
    {
        var store = new FakeTokenStore("tokens-test") { Data = System.Text.Encoding.UTF8.GetBytes(MicrosoftSignInTests.TwoAccountCache()) };
        var app = PublicClientApplicationBuilder.Create(MicrosoftSignInTests.ClientId).Build();
        MsalCacheBinder.Bind(app.UserTokenCache, store, NullLogger.Instance);
        var accounts = (await app.GetAccountsAsync()).ToList();
        Assert.Equal(2, accounts.Count);

        await Auth.MicrosoftSignIn.RemoveOtherAccountsAsync(app, accounts.Single(a => a.Username == "second@example.com"));

        Assert.True(store.Writes > 0);
        var reloaded = PublicClientApplicationBuilder.Create(MicrosoftSignInTests.ClientId).Build();
        MsalCacheBinder.Bind(reloaded.UserTokenCache, store, NullLogger.Instance);
        Assert.Equal("second@example.com", Assert.Single(await reloaded.GetAccountsAsync()).Username);
    }
}
