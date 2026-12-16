using System.Security.Cryptography;
using AfterHoursDecline.Security;
using Microsoft.Identity.Client.Extensions.Msal;

namespace AfterHoursDecline.Tests;

public sealed class MigratingTokenStoreTests : IDisposable
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly string KeyText = Convert.ToBase64String(Key);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTokenStores _protected = new();
    private readonly CapturingLogger<MigratingTokenStoreTests> _logger = new();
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
    public void Upgrade_OldFileWithKey_MovesToProtected_AndDeletesOld()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-owner");

        Assert.Equal([1, 2, 3], store.Read());
        Assert.Equal([1, 2, 3], store.Read());

        Assert.Equal([1, 2, 3], _protected.Stores["tokens-owner.protected"].Data);
        Assert.Equal(1, _protected.Stores["tokens-owner.protected"].Writes);
        Assert.False(File.Exists(OldPath("tokens-owner")));
        var moved = Assert.Single(_logger.Information, m => m.Contains("Moved"));
        Assert.Contains("tokens-owner.bin", moved);
        Assert.DoesNotContain(_dir, moved);
        Assert.Contains("test protection", moved);
        Assert.Contains("AHD_ENCRYPTION_KEY", moved);
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public void Upgrade_OldFileWithoutKey_WarnsOnce_KeepsOld()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, key: null).Open("tokens-owner");

        Assert.Null(store.Read());
        Assert.Null(store.Read());

        Assert.True(File.Exists(OldPath("tokens-owner")));
        Assert.Equal(0, _protected.Stores["tokens-owner.protected"].Writes);
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("tokens-owner.bin", warning);
        Assert.DoesNotContain(_dir, warning);
        Assert.Contains("AHD_ENCRYPTION_KEY", warning);
        Assert.Contains("sign-in", warning);
    }

    [Fact]
    public void Upgrade_OldFileWrongKey_WarnsOnce_KeepsOld()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], RandomNumberGenerator.GetBytes(32));
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-owner");

        Assert.Null(store.Read());
        Assert.Null(store.Read());

        Assert.True(File.Exists(OldPath("tokens-owner")));
        Assert.Equal(0, _protected.Stores["tokens-owner.protected"].Writes);
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("AHD_ENCRYPTION_KEY", warning);
        Assert.Contains("sign-in", warning);
        Assert.DoesNotContain(KeyText, warning);
        Assert.DoesNotContain(_dir, warning);
    }

    [Fact]
    public void Upgrade_ProtectedStoreHasData_LeavesTheOldFileAlone()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], Key);
        var factory = Factory(protectionAvailable: true, KeyText);
        var store = factory.Open("tokens-owner");
        _protected.Stores["tokens-owner.protected"].Data = [9];

        Assert.Equal([9], store.Read());

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-owner"), Key).Read());
        Assert.DoesNotContain(_logger.Information, m => m.Contains("Moved"));
        Assert.Empty(_logger.Warnings);
    }

    [Fact]
    public void Upgrade_ProtectedWriteFails_KeepsTheOldFile()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], Key);
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-owner");
        _protected.Stores["tokens-owner.protected"].FailWrites = true;

        Assert.Throws<IOException>(() => store.Read());

        Assert.Equal([1, 2, 3], new EncryptedFileStore(OldPath("tokens-owner"), Key).Read());
    }

    [Fact]
    public void Delete_RemovesTheProtectedItemAndTheOldFile()
    {
        WriteOldFile("tokens-owner", [1, 2, 3], RandomNumberGenerator.GetBytes(32));
        var store = Factory(protectionAvailable: true, KeyText).Open("tokens-owner");
        store.Write([4]);

        store.Delete();

        Assert.Equal(1, _protected.Stores["tokens-owner.protected"].Deletes);
        Assert.False(File.Exists(OldPath("tokens-owner")));
    }
}
