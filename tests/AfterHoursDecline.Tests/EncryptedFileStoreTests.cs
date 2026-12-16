using System.Runtime.Versioning;
using System.Security.Cryptography;
using AfterHoursDecline.Security;

namespace AfterHoursDecline.Tests;

public sealed class EncryptedFileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    private string FilePath => Path.Combine(_dir, "tokens-test.bin");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public void WriteRead_RoundTrips()
    {
        var key = NewKey();
        var data = "cache contents"u8.ToArray();
        new EncryptedFileStore(FilePath, key).Write(data);

        Assert.Equal(data, new EncryptedFileStore(FilePath, key).Read());
        Assert.NotEqual(data, File.ReadAllBytes(FilePath).AsSpan(28).ToArray());
    }

    [Fact]
    public void Read_WrongKey_Throws()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.ThrowsAny<CryptographicException>(() => new EncryptedFileStore(FilePath, NewKey()).Read());
    }

    [Fact]
    public void Read_TamperedByte_Throws()
    {
        var key = NewKey();
        var store = new EncryptedFileStore(FilePath, key);
        store.Write([1, 2, 3, 4, 5]);
        var blob = File.ReadAllBytes(FilePath);
        blob[^1] ^= 0xFF;
        File.WriteAllBytes(FilePath, blob);

        Assert.ThrowsAny<CryptographicException>(() => store.Read());
    }

    [Fact]
    public void Read_MissingFile_ReturnsNull()
    {
        Assert.Null(new EncryptedFileStore(FilePath, NewKey()).Read());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(33)]
    public void Constructor_KeyNot32Bytes_Throws(int length)
    {
        var ex = Assert.Throws<ArgumentException>(() => new EncryptedFileStore(FilePath, new byte[length]));

        Assert.Contains("32", ex.Message);
    }

    [Fact]
    public void Write_Succeeds_LeavesOnlyTheFile()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.Equal([FilePath], Directory.GetFileSystemEntries(_dir));
    }

    [Fact]
    public void Write_MoveFails_DeletesTempFile()
    {
        Directory.CreateDirectory(FilePath);

        var ex = Record.Exception(() => new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.ToString());
        Assert.Equal([FilePath], Directory.GetFileSystemEntries(_dir));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Write_OnUnix_KeepsFolderAndFilePrivate()
    {
        new EncryptedFileStore(FilePath, NewKey()).Write([1, 2, 3]);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_dir));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [UnixFact]
    [UnsupportedOSPlatform("windows")]
    public void Read_OnUnix_MakesAnExistingFilePrivate()
    {
        var key = NewKey();
        new EncryptedFileStore(FilePath, key).Write([1, 2, 3]);
        File.SetUnixFileMode(FilePath, (UnixFileMode)0b110_100_100);

        new EncryptedFileStore(FilePath, key).Read();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(FilePath));
    }

    [Fact]
    public void Write_WhileAnotherWriterHoldsItsTempFile_ReplacesTheFileWithoutTouchingTheOtherTemp()
    {
        var key = NewKey();
        Directory.CreateDirectory(_dir);
        var otherTemp = FilePath + ".tmp";
        using (var other = new FileStream(otherTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            other.Write([9, 9, 9]);

            new EncryptedFileStore(FilePath, key).Write([1, 2, 3]);
        }

        Assert.Equal([1, 2, 3], new EncryptedFileStore(FilePath, key).Read());
        Assert.Equal([9, 9, 9], File.ReadAllBytes(otherTemp));
        Assert.Equal([FilePath, otherTemp], Directory.GetFiles(_dir).Order());
    }

    [Fact]
    public void Write_WhileAnotherCopyIsReadingTheFile_StillReplacesIt()
    {
        var key = NewKey();
        var store = new EncryptedFileStore(FilePath, key);
        store.Write([1, 2, 3]);

        using (EncryptedFileStore.OpenForRead(FilePath))
        {
            store.Write([4, 5, 6]);
        }

        Assert.Equal([4, 5, 6], store.Read());
    }

    [Fact]
    public void Delete_RemovesTheFile_AndIsQuietWhenItIsGone()
    {
        var store = new EncryptedFileStore(FilePath, NewKey());
        store.Write([1, 2, 3]);

        store.Delete();
        store.Delete();

        Assert.False(File.Exists(FilePath));
        Assert.Equal(FilePath, store.Name);
        Assert.Equal("your encryption key", store.Protection);
    }
}
