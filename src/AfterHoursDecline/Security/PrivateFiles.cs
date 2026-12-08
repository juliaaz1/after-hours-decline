namespace AfterHoursDecline.Security;

public static class PrivateFiles
{
    public static void CreateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, Constants.PrivateFolderMode);
        }
    }

    public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share)
    {
        var options = new FileStreamOptions { Mode = mode, Access = access, Share = share };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = Constants.PrivateFileMode;
        }
        return new FileStream(path, options);
    }

    public static void WriteThenMove(string path, ReadOnlySpan<byte> data, Action<string> move)
    {
        var temp = $"{path}.{Guid.NewGuid():N}{Constants.TempFileExtension}";
        try
        {
            using (var stream = Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            move(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
