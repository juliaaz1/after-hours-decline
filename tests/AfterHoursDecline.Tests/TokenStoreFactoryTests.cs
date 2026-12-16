using System.Security.Cryptography;
using AfterHoursDecline.Security;
using Microsoft.Identity.Client.Extensions.Msal;

namespace AfterHoursDecline.Tests;

public sealed class TokenStoreFactoryTests : IDisposable
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly string KeyText = Convert.ToBase64String(Key);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTokenStores _protected = new();
    private readonly CapturingLogger<TokenStoreFactoryTests> _logger = new();
    private readonly List<string> _verifiedDirectories = [];

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    private TokenStoreFactory Factory(
        bool protectionAvailable, string? key, Exception? unavailableReason = null, string? protectionMode = null) =>
        new(
            name => name switch
            {
                "AHD_DATA_DIR" => _dir,
                "AHD_ENCRYPTION_KEY" => key,
                "AHD_TOKEN_PROTECTION" => protectionMode,
                _ => null
            },
            _logger,
            directory =>
            {
                _verifiedDirectories.Add(directory);
                if (!protectionAvailable)
                {
                    throw unavailableReason ?? new MsalCachePersistenceException(
                        "Persistence check failed.", new DllNotFoundException("Sample library is missing."));
                }
            },
            (directory, fileName) =>
            {
                Assert.Equal(_dir, directory);
                return _protected.Open(fileName);
            });

    private string OldPath(string item) => Path.Combine(_dir, item + ".bin");

    private void WriteOldFile(string item, byte[] data, byte[] key) => new EncryptedFileStore(OldPath(item), key).Write(data);

    [Fact]
    public void ProtectionAvailable_UsesProtectedStore_EvenWithKeySet()
    {
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], _protected.Stores["tokens-work.protected"].Data);
        Assert.Equal("test protection", store.Protection);
        Assert.False(File.Exists(OldPath("tokens-work")));
        var info = Assert.Single(_logger.Information);
        Assert.Contains(ProtectedTokenStore.SystemProtection, info);
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ProtectionAvailable_VerifiesOnceInTheDataFolder_AndLogsOnce()
    {
        var factory = Factory(protectionAvailable: true, key: null);

        Assert.Empty(factory.CheckEnvironment());
        factory.EnsureAvailable();
        factory.Open("tokens-work");
        factory.Open("google-abc");

        Assert.Equal([_dir], _verifiedDirectories);
        Assert.Single(_logger.Information);
        Assert.Equal(_dir, factory.Directory);
    }

    [Fact]
    public void ProtectionUnavailable_WithKey_UsesTheKeyFile()
    {
        var store = Factory(protectionAvailable: false, KeyText).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
        Assert.Equal("your encryption key", store.Protection);
        Assert.Empty(_protected.Stores);
        Assert.Contains(_logger.Information, m => m.Contains("Sample library is missing."));
        Assert.Contains(_logger.Information, m => m.Contains("protected with AHD_ENCRYPTION_KEY"));
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ProtectionUnavailable_KeyFileIsTheCurrentFile_AndIsNotMoved()
    {
        WriteOldFile("tokens-work", [4, 5, 6], Key);

        var store = Factory(protectionAvailable: false, KeyText).Open("tokens-work");

        Assert.Equal([4, 5, 6], store.Read());
        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
    }

    [Fact]
    public void ProtectionUnavailable_NoKey_FailsAskingForTheKey()
    {
        var factory = Factory(protectionAvailable: false, key: null);

        var ex = Assert.Throws<DeclineConfigurationException>(() => factory.Open("tokens-work"));

        Assert.Contains(ProtectedTokenStore.SystemProtection, ex.Message);
        Assert.Contains("AHD_ENCRYPTION_KEY", ex.Message);
        Assert.Contains("setup guide", ex.Message);
        Assert.Equal([ex.Message], factory.CheckEnvironment());
        Assert.Throws<DeclineConfigurationException>(factory.EnsureAvailable);
        Assert.Equal(3, _verifiedDirectories.Count);
    }

    [Theory]
    [InlineData("not base64!", "not valid base64")]
    [InlineData("AAAAAAAAAAA=", "must decode to 32 bytes")]
    public void ProtectionUnavailable_InvalidKey_ReportsTheKeyProblem(string key, string expected)
    {
        var errors = Factory(protectionAvailable: false, key).CheckEnvironment();

        var error = Assert.Single(errors);
        Assert.Contains("AHD_ENCRYPTION_KEY", error);
        Assert.Contains(expected, error);
        Assert.DoesNotContain(key, error);
    }

    [Fact]
    public void ProtectionCheckNotSupported_FallsBackToTheKey()
    {
        var store = Factory(protectionAvailable: false, KeyText, new PlatformNotSupportedException()).Open("tokens-work");

        Assert.Equal("your encryption key", store.Protection);
    }

    [Theory]
    [InlineData("key")]
    [InlineData(" Key ")]
    public void ForcedKey_WithProtectionAvailable_UsesTheKeyFileAndSkipsTheCheck(string mode)
    {
        var store = Factory(protectionAvailable: true, KeyText, protectionMode: mode).Open("tokens-work");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-work"), Key).Read());
        Assert.Equal("your encryption key", store.Protection);
        Assert.Empty(_protected.Stores);
        Assert.Empty(_verifiedDirectories);
        var info = Assert.Single(_logger.Information);
        Assert.Contains("AHD_ENCRYPTION_KEY", info);
        Assert.Contains("AHD_TOKEN_PROTECTION", info);
        Assert.DoesNotContain(KeyText, string.Join("\n", _logger.Messages));
    }

    [Fact]
    public void ForcedKey_OldFileIsTheCurrentFile_AndIsNotMoved()
    {
        WriteOldFile("tokens-work", [4, 5, 6], Key);

        var store = Factory(protectionAvailable: true, KeyText, protectionMode: "key").Open("tokens-work");

        Assert.Equal([4, 5, 6], store.Read());
        Assert.True(File.Exists(OldPath("tokens-work")));
        Assert.Empty(_protected.Stores);
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
    }

    [Theory]
    [InlineData(null, "is not set")]
    [InlineData("not base64!", "not valid base64")]
    public void ForcedKey_WithoutAValidKey_ReportsTheKeyProblem(string? key, string expected)
    {
        var factory = Factory(protectionAvailable: true, key, protectionMode: "key");

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains("AHD_ENCRYPTION_KEY", error);
        Assert.Contains(expected, error);
        Assert.Throws<DeclineConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Empty(_verifiedDirectories);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("auto")]
    [InlineData("AUTO")]
    public void AutoMode_UsesProtectionWhenAvailable(string? mode)
    {
        var store = Factory(protectionAvailable: true, KeyText, protectionMode: mode).Open("tokens-work");

        Assert.Equal("test protection", store.Protection);
        Assert.Single(_verifiedDirectories);
    }

    [Fact]
    public void AutoMode_FallsBackToTheKeyWhenProtectionIsUnavailable()
    {
        var store = Factory(protectionAvailable: false, KeyText, protectionMode: "auto").Open("tokens-work");

        Assert.Equal("your encryption key", store.Protection);
    }

    [Fact]
    public void InvalidMode_IsAConfigurationErrorNamingTheAllowedValues()
    {
        var factory = Factory(protectionAvailable: true, KeyText, protectionMode: "keychain");

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains("AHD_TOKEN_PROTECTION", error);
        Assert.Contains("auto", error);
        Assert.Contains("key", error);
        Assert.DoesNotContain("keychain", error);
        Assert.Throws<DeclineConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Empty(_verifiedDirectories);
    }

    public static TheoryData<Exception> FolderFailures() =>
    [
        new UnauthorizedAccessException("Access to the path is denied."),
        new IOException("The disk is full.")
    ];

    [Theory]
    [MemberData(nameof(FolderFailures))]
    public void DataFolderUnusable_IsAConfigurationErrorNamingTheFolder(Exception failure)
    {
        var factory = Factory(protectionAvailable: false, KeyText, failure);

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains(_dir, error);
        Assert.Contains(failure.Message, error);
        var ex = Assert.Throws<DeclineConfigurationException>(() => factory.Open("tokens-work"));
        Assert.Same(failure, ex.InnerException);
    }

    [Fact]
    public void ProtectionCheckFailsOnce_IsTriedAgainNextTime()
    {
        var fails = true;
        var factory = new TokenStoreFactory(
            name => name == "AHD_DATA_DIR" ? _dir : null,
            _logger,
            _ =>
            {
                if (fails)
                {
                    fails = false;
                    throw new IOException("Not ready yet.");
                }
            },
            (_, fileName) => _protected.Open(fileName));

        Assert.Single(factory.CheckEnvironment());
        Assert.Empty(factory.CheckEnvironment());
    }

    [Fact]
    public void KeyMode_UsesKeyFile()
    {
        var factory = Factory(protectionAvailable: true, KeyText, protectionMode: "key");
        var store = factory.Open("tokens-owner");

        store.Write([1, 2, 3]);

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-owner"), Key).Read());
        Assert.Equal("your encryption key", factory.Protection);
        Assert.Empty(_protected.Stores);
    }

    [Fact]
    public void NoProtection_NoKey_NamesTheVariable()
    {
        var factory = Factory(protectionAvailable: false, key: null);

        var error = Assert.Single(factory.CheckEnvironment());

        Assert.Contains("AHD_ENCRYPTION_KEY", error);
        Assert.Contains(ProtectedTokenStore.SystemProtection, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankDataDir_UsesDefault(string? dataDir)
    {
        var factory = new TokenStoreFactory(
            name => name == "AHD_DATA_DIR" ? dataDir : null, _logger, _ => { }, (_, fileName) => _protected.Open(fileName));

        Assert.Equal("./data", factory.Directory);
    }

    [Fact]
    public void Protection_ProtectionAvailable_NamesTheSystemStorage()
    {
        var factory = Factory(protectionAvailable: true, key: null);

        Assert.Equal(ProtectedTokenStore.SystemProtection, factory.Protection);
        Assert.Contains(factory.Protection, new[] { "Windows", "the macOS Keychain", "the keyring" });
    }

    [Theory]
    [InlineData(true, false, "Saved sign-ins can't be protected with Windows. Set AHD_ENCRYPTION_KEY as the setup guide describes.")]
    [InlineData(false, true, "Saved sign-ins can't be protected with the macOS Keychain. Set AHD_ENCRYPTION_KEY as the setup guide describes.")]
    [InlineData(false, false, "Saved sign-ins can't be protected with the keyring. Set AHD_ENCRYPTION_KEY as the setup guide describes.")]
    public void NoProtection_NoKey_NamesEachSystemsProtection(bool isWindows, bool isMacOS, string expected)
    {
        Assert.Equal(expected, TokenStoreFactory.ProtectionUnavailableText(ProtectedTokenStore.ProtectionName(isWindows, isMacOS)));
    }

    [Fact]
    public void NoProtection_NoKey_NamesThisSystemsProtection()
    {
        var factory = Factory(protectionAvailable: false, key: null);

        Assert.Equal(
            [TokenStoreFactory.ProtectionUnavailableText(ProtectedTokenStore.SystemProtection)],
            factory.CheckEnvironment());
    }

    [Fact]
    public void BlankKey_CountsAsUnset()
    {
        var factory = Factory(protectionAvailable: false, key: "  ");

        Assert.Contains(ProtectedTokenStore.SystemProtection, Assert.Single(factory.CheckEnvironment()));
    }
}
