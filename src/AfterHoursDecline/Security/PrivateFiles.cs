namespace AfterHoursDecline.Security;

public static class PrivateFiles
{
    public static void CreateDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
            return;
        }
        Directory.CreateDirectory(directory, Constants.PrivateFolderMode);
        try
        {
            File.SetUnixFileMode(directory, Constants.PrivateFolderMode);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }
    }

    public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share)
    {
        var options = new FileStreamOptions { Mode = mode, Access = access, Share = share };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = Constants.PrivateFileMode;
        }
        var stream = new FileStream(path, options);
        MakePrivate(stream);
        return stream;
    }

    public static void MakePrivate(FileStream stream)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(stream.SafeFileHandle, Constants.PrivateFileMode);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }
    }

    public static void MakePrivate(string path)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(path))
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(path, Constants.PrivateFileMode);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
        }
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
