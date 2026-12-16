using System.Security.Cryptography;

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

    // True when this user can make a file in folder. Makes a file there and deletes it on close.
    public static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, Constants.WriteCheckFilePrefix + Guid.NewGuid().ToString(Constants.GuidFileFormat));
            using var stream = new FileStream(
                probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, Constants.WriteCheckBufferBytes, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void WriteAtomically(string path, Action<Stream> writeContent) =>
        WriteAtomically(path, writeContent, _ => true);

    // Calls beforeMove with the path of the written and closed temp file. When it returns false, the temp file is deleted,
    // the file at path is left as it was, and this returns false.
    public static bool WriteAtomically(string path, Action<Stream> writeContent, Func<string, bool> beforeMove) =>
        WriteAtomically(path, writeContent, beforeMove, Thread.Sleep);

    // waitBeforeRetry waits before each new try to replace a file another program holds open.
    internal static bool WriteAtomically(
        string path, Action<Stream> writeContent, Func<string, bool> beforeMove, Action<TimeSpan> waitBeforeRetry)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (directory is not null)
        {
            CreateDirectory(directory);
        }
        var temp = fullPath + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Constants.TempFileRandomBytes))
            + Constants.TempFileExtension;
        try
        {
            using (var stream = Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                writeContent(stream);
                stream.Flush(flushToDisk: true);
            }
            if (!beforeMove(temp))
            {
                File.Delete(temp);
                return false;
            }
            MoveOver(temp, fullPath, waitBeforeRetry);
            return true;
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    // Puts source in place of target. While another program holds target open, tries again a few times before throwing.
    private static void MoveOver(string source, string target, Action<TimeSpan> waitBeforeRetry)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Replace(source, target);
                return;
            }
            catch (Exception ex) when (attempt < Constants.ReplaceFileAttempts && IsHeldOpen(ex))
            {
                waitBeforeRetry(TimeSpan.FromMilliseconds(Constants.ReplaceFileRetryMilliseconds));
            }
        }
    }

    // File.Replace works while another program has target open for reading with delete sharing, which a move over it does not.
    private static void Replace(string source, string target)
    {
        if (File.Exists(target))
        {
            try
            {
                File.Replace(source, target, null);
                return;
            }
            catch (FileNotFoundException)
            {
            }
        }
        File.Move(source, target, overwrite: true);
    }

    private static bool IsHeldOpen(Exception ex) =>
        ex is UnauthorizedAccessException
        || ex is IOException && ex.HResult is Constants.SharingViolationHResult or Constants.AccessDeniedHResult;
}
