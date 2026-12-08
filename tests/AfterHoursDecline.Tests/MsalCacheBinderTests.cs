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
}
