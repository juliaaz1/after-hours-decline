using System.Security.Cryptography;

namespace AfterHoursDecline.Security;

public sealed class EncryptedFileStore(string path, byte[] key)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key = key.Length == Constants.EncryptionKeyBytes
        ? key
        : throw new ArgumentException(
            $"The encryption key must be {Constants.EncryptionKeyBytes} bytes, but is {key.Length}.", nameof(key));

    public string Path { get; } = path;

    public byte[]? Read()
    {
        if (!File.Exists(Path))
        {
            return null;
        }
        byte[] blob;
        using (var stream = OpenForRead(Path))
        {
            blob = new byte[stream.Length];
            stream.ReadExactly(blob);
        }
        if (blob.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The encrypted file is too short.");
        }
        var nonce = blob.AsSpan(0, NonceSize);
        var tag = blob.AsSpan(NonceSize, TagSize);
        var cipher = blob.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    internal static FileStream OpenForRead(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        PrivateFiles.MakePrivate(stream);
        return stream;
    }

    public void Write(byte[] data)
    {
        var blob = new byte[NonceSize + TagSize + data.Length];
        var nonce = blob.AsSpan(0, NonceSize);
        var tag = blob.AsSpan(NonceSize, TagSize);
        var cipher = blob.AsSpan(NonceSize + TagSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, cipher, tag);

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (directory is not null)
        {
            PrivateFiles.CreateDirectory(directory);
        }
        PrivateFiles.WriteThenMove(Path, blob, temp =>
        {
            if (File.Exists(Path))
            {
                File.Replace(temp, Path, null);
            }
            else
            {
                File.Move(temp, Path);
            }
        });
    }
}
